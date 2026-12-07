using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.MasterSerializer
{
    /// <summary>
    /// <see cref="MasterDataProvider{TDatabase}"/> を Fluent に構築するためのエントリポイント。
    /// </summary>
    public static class MasterDataProvider
    {
        public static MasterDataProviderBuilder<TDatabase> Create<TDatabase>(Func<byte[], TDatabase> databaseFactory)
            where TDatabase : class
        {
            if (databaseFactory == null)
            {
                throw new ArgumentNullException(nameof(databaseFactory));
            }

            return new MasterDataProviderBuilder<TDatabase>(databaseFactory);
        }
    }

    /// <summary>
    /// Pure C# のマスタデータプロバイダ。
    /// 同時ロードの共有、安全なホットリロード、アンロード、および C# イベントによる状態通知を提供する。
    /// </summary>
    public sealed class MasterDataProvider<TDatabase> : IMasterDataProvider<TDatabase>
        where TDatabase : class
    {
        private static readonly Action<ILogger, string, int, int, Exception?> _logLoaded = LoggerMessage.Define<
            string,
            int,
            int
        >(
            LogLevel.Information,
            new EventId(1, "MasterDataLoaded"),
            "Loaded master data '{Key}' ({ByteCount} bytes, load #{LoadCount})."
        );

        private static readonly Action<ILogger, string, Exception?> _logLoadFailed = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2, "MasterDataLoadFailed"),
            "Failed to load master data '{Key}'."
        );

        private static readonly Action<ILogger, string, Exception?> _logUnloaded = LoggerMessage.Define<string>(
            LogLevel.Information,
            new EventId(3, "MasterDataUnloaded"),
            "Unloaded master data '{Key}'."
        );

        private readonly object _gate = new();
        private readonly string _key;
        private readonly IMasterDataBinaryLoader _loader;
        private readonly Func<byte[], TDatabase> _databaseFactory;
        private readonly ILogger<MasterDataProvider<TDatabase>> _logger;
        private readonly Func<DateTimeOffset> _utcNow;

        private TDatabase? _database;
        private Task<TDatabase>? _inFlightLoad;
        private int _lastByteCount;
        private int _loadCount;
        private DateTimeOffset? _lastLoadedAtUtc;
        private Exception? _lastError;
        private bool _disposed;

        public MasterDataProvider(
            string key,
            IMasterDataBinaryLoader loader,
            Func<byte[], TDatabase> databaseFactory,
            ILogger<MasterDataProvider<TDatabase>>? logger = null,
            Func<DateTimeOffset>? utcNowProvider = null
        )
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key must not be empty or whitespace.", nameof(key));
            }

            _key = key;
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _databaseFactory = databaseFactory ?? throw new ArgumentNullException(nameof(databaseFactory));
            _logger = logger ?? NullLogger<MasterDataProvider<TDatabase>>.Instance;
            _utcNow = utcNowProvider ?? (() => DateTimeOffset.UtcNow);
        }

        public string Key => _key;

        public bool IsLoaded
        {
            get
            {
                lock (_gate)
                {
                    return !_disposed && _database != null;
                }
            }
        }

        public int LastByteCount
        {
            get
            {
                lock (_gate)
                {
                    return _lastByteCount;
                }
            }
        }

        public int LoadCount
        {
            get
            {
                lock (_gate)
                {
                    return _loadCount;
                }
            }
        }

        public DateTimeOffset? LastLoadedAtUtc
        {
            get
            {
                lock (_gate)
                {
                    return _lastLoadedAtUtc;
                }
            }
        }

        public Exception? LastError
        {
            get
            {
                lock (_gate)
                {
                    return _lastError;
                }
            }
        }

        public TDatabase Database
        {
            get
            {
                lock (_gate)
                {
                    ThrowIfDisposedLocked();
                    return _database
                        ?? throw new MasterDataLoadException(
                            $"{nameof(MasterDataProvider<TDatabase>)} for '{_key}' has not been loaded yet."
                        );
                }
            }
        }

        public event Action<MasterDataLoadedEventArgs<TDatabase>>? Loaded;

        public event Action<MasterDataLoadFailedEventArgs>? LoadFailed;

        public event Action? Unloaded;

        public event Action<bool>? IsLoadedChanged;

        public bool TryGetDatabase([NotNullWhen(true)] out TDatabase? database)
        {
            lock (_gate)
            {
                if (_disposed || _database == null)
                {
                    database = null;
                    return false;
                }

                database = _database;
                return true;
            }
        }

        public ValueTask<TDatabase> LoadAsync(CancellationToken cancellationToken = default)
        {
            Task<TDatabase> sharedTask;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                if (_database != null)
                {
                    return new ValueTask<TDatabase>(_database);
                }

                if (_inFlightLoad != null)
                {
                    sharedTask = _inFlightLoad;
                }
                else
                {
                    sharedTask = StartNewLoadLocked(cancellationToken);
                }
            }

            return AwaitSharedLoadAsync(sharedTask, cancellationToken);
        }

        public ValueTask<TDatabase> ReloadAsync(CancellationToken cancellationToken = default)
        {
            Task<TDatabase> sharedTask;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                sharedTask = _inFlightLoad ?? StartNewLoadLocked(cancellationToken);
            }

            return AwaitSharedLoadAsync(sharedTask, cancellationToken);
        }

        public async ValueTask ReloadUntypedAsync(CancellationToken cancellationToken = default)
        {
            _ = await ReloadAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Unload()
        {
            bool wasLoaded;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                wasLoaded = _database != null;
                _database = null;
                _lastByteCount = 0;
            }

            if (wasLoaded)
            {
                _logUnloaded(_logger, _key, null);
                Unloaded?.Invoke();
                IsLoadedChanged?.Invoke(false);
            }
        }

        public void Dispose()
        {
            bool wasLoaded;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                wasLoaded = _database != null;
                _disposed = true;
                _database = null;
                _inFlightLoad = null;
            }

            if (wasLoaded)
            {
                Unloaded?.Invoke();
                IsLoadedChanged?.Invoke(false);
            }
        }

        private Task<TDatabase> StartNewLoadLocked(CancellationToken initialCancellationToken)
        {
            var tcs = new TaskCompletionSource<TDatabase>(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = tcs.Task;
            _inFlightLoad = task;
            _ = ExecuteLoadAsync(tcs, task, initialCancellationToken);
            return task;
        }

        private async Task ExecuteLoadAsync(
            TaskCompletionSource<TDatabase> tcs,
            Task<TDatabase> trackedTask,
            CancellationToken cancellationToken
        )
        {
            try
            {
                var bytes = await _loader.LoadAsync(_key, cancellationToken).ConfigureAwait(false);
                if (bytes == null)
                {
                    throw new MasterDataLoadException($"Loader returned null bytes for '{_key}'.");
                }

                var database = _databaseFactory(bytes)
                    ?? throw new MasterDataLoadException($"Database factory returned null for '{_key}'.");

                var loadedAt = _utcNow();
                bool notifyIsLoadedChanged = false;
                int loadCount;
                bool committed;

                lock (_gate)
                {
                    if (_inFlightLoad == trackedTask)
                    {
                        _inFlightLoad = null;
                    }

                    if (_disposed)
                    {
                        committed = false;
                        loadCount = _loadCount;
                    }
                    else
                    {
                        var wasLoaded = _database != null;
                        _database = database;
                        _lastByteCount = bytes.Length;
                        _loadCount++;
                        _lastLoadedAtUtc = loadedAt;
                        _lastError = null;
                        loadCount = _loadCount;
                        notifyIsLoadedChanged = !wasLoaded;
                        committed = true;
                    }
                }

                if (committed)
                {
                    _logLoaded(_logger, _key, bytes.Length, loadCount, null);
                    tcs.TrySetResult(database);
                    Loaded?.Invoke(
                        new MasterDataLoadedEventArgs<TDatabase>(database, _key, bytes.Length, loadCount, loadedAt)
                    );
                    if (notifyIsLoadedChanged)
                    {
                        IsLoadedChanged?.Invoke(true);
                    }
                }
                else
                {
                    tcs.TrySetException(new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>)));
                }
            }
            catch (OperationCanceledException ex)
            {
                ClearInFlight(trackedTask);
                tcs.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                var failedAt = _utcNow();
                var wrapped =
                    ex is MasterDataLoadException
                        ? ex
                        : new MasterDataLoadException($"Failed to load master data '{_key}'.", ex);

                bool notifyFailed;
                lock (_gate)
                {
                    if (_inFlightLoad == trackedTask)
                    {
                        _inFlightLoad = null;
                    }

                    notifyFailed = !_disposed;
                    if (notifyFailed)
                    {
                        _lastError = wrapped;
                    }
                }

                if (notifyFailed)
                {
                    _logLoadFailed(_logger, _key, wrapped);
                }

                tcs.TrySetException(wrapped);
                if (notifyFailed)
                {
                    LoadFailed?.Invoke(new MasterDataLoadFailedEventArgs(_key, wrapped, failedAt));
                }
            }
        }

        private void ClearInFlight(Task<TDatabase> trackedTask)
        {
            lock (_gate)
            {
                if (_inFlightLoad == trackedTask)
                {
                    _inFlightLoad = null;
                }
            }
        }

        private static ValueTask<TDatabase> AwaitSharedLoadAsync(
            Task<TDatabase> task,
            CancellationToken cancellationToken
        )
        {
            if (task.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                return new ValueTask<TDatabase>(task);
            }

            return new ValueTask<TDatabase>(WaitWithCancellationAsync(task, cancellationToken));
        }

        private static async Task<TDatabase> WaitWithCancellationAsync(
            Task<TDatabase> task,
            CancellationToken cancellationToken
        )
        {
            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
            if (completed == cancelTcs.Task)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(false);
        }

        private void ThrowIfDisposedLocked()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>));
            }
        }
    }
}
