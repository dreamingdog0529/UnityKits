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

        private static readonly Action<ILogger, string, Exception?> _logEventHandlerFailed =
            LoggerMessage.Define<string>(
                LogLevel.Error,
                new EventId(4, "MasterDataEventHandlerFailed"),
                "An event subscriber for master data '{Key}' threw an exception."
            );

        private readonly object _gate = new();
        private readonly string _key;
        private readonly IMasterDataBinaryLoader _loader;
        private readonly Func<byte[], TDatabase> _databaseFactory;
        private readonly ILogger<MasterDataProvider<TDatabase>> _logger;
        private readonly Func<DateTimeOffset> _utcNow;

        private volatile TDatabase? _database;
        private InFlightLoad? _inFlightLoad;
        private long _generation;
        private int _lastByteCount;
        private int _loadCount;
        private DateTimeOffset? _lastLoadedAtUtc;
        private Exception? _lastError;
        private volatile bool _disposed;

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

        public bool IsLoaded => !_disposed && _database != null;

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
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>));
                }

                return _database
                    ?? throw new MasterDataLoadException(
                        $"{nameof(MasterDataProvider<TDatabase>)} for '{_key}' has not been loaded yet."
                    );
            }
        }

        public event Action<MasterDataLoadedEventArgs<TDatabase>>? Loaded;

        public event Action<MasterDataLoadFailedEventArgs>? LoadFailed;

        public event Action? Unloaded;

        public event Action<bool>? IsLoadedChanged;

        public bool TryGetDatabase([NotNullWhen(true)] out TDatabase? database)
        {
            if (_disposed)
            {
                database = null;
                return false;
            }

            var current = _database;
            if (current == null)
            {
                database = null;
                return false;
            }

            database = current;
            return true;
        }

        public ValueTask<TDatabase> LoadAsync(CancellationToken cancellationToken = default) =>
            LoadCoreAsync(useCache: true, cancellationToken);

        public ValueTask<TDatabase> ReloadAsync(CancellationToken cancellationToken = default) =>
            LoadCoreAsync(useCache: false, cancellationToken);

        private ValueTask<TDatabase> LoadCoreAsync(bool useCache, CancellationToken cancellationToken)
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>));
            }

            if (useCache)
            {
                var cached = _database;
                if (cached != null)
                {
                    return new ValueTask<TDatabase>(cached);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<TDatabase>(Task.FromCanceled<TDatabase>(cancellationToken));
            }

            InFlightLoad? sharedLoad = null;
            ValueTask<byte[]> pendingBytesTask = default;
            CancellationTokenSource? ctsToCancel = null;
            bool startedAsync = false;

            bool syncCompleted = false;
            TDatabase? syncLoadedDatabase = null;
            int syncLoadedByteCount = 0;
            int syncLoadCount = 0;
            DateTimeOffset syncLoadedAt = default;
            bool syncNotifyIsLoadedChanged = false;
            bool syncDisposed = false;
            bool syncCanceled = false;
            Exception? syncFailedException = null;
            DateTimeOffset syncFailedAt = default;
            bool syncNotifyFailed = false;

            lock (_gate)
            {
                ThrowIfDisposedLocked();
                if (useCache)
                {
                    var current = _database;
                    if (current != null)
                    {
                        return new ValueTask<TDatabase>(current);
                    }
                }

                if (_inFlightLoad != null)
                {
                    sharedLoad = _inFlightLoad;
                    sharedLoad.WaiterCount++;
                }
                else
                {
                    var startGeneration = _generation;
                    var inFlight = new InFlightLoad(startGeneration);
                    try
                    {
                        var loadTask = _loader.LoadAsync(_key, inFlight.Token);
                        if (!loadTask.IsCompleted)
                        {
                            if (_disposed || startGeneration != _generation)
                            {
                                ctsToCancel = inFlight.BeginCancelLocked();
                            }
                            else
                            {
                                _inFlightLoad = inFlight;
                            }

                            inFlight.WaiterCount++;
                            sharedLoad = inFlight;
                            pendingBytesTask = loadTask;
                            startedAsync = true;
                        }
                        else
                        {
                            inFlight.Completed = true;
                            inFlight.Dispose();
                            syncCompleted = true;

                            var bytes = loadTask.GetAwaiter().GetResult();
                            if (bytes == null)
                            {
                                throw new MasterDataLoadException($"Loader returned null bytes for '{_key}'.");
                            }

                            var database = _databaseFactory(bytes)
                                ?? throw new MasterDataLoadException($"Database factory returned null for '{_key}'.");

                            syncLoadedAt = _utcNow();
                            syncLoadedByteCount = bytes.Length;

                            if (_disposed)
                            {
                                syncDisposed = true;
                            }
                            else if (startGeneration != _generation)
                            {
                                syncCanceled = true;
                            }
                            else
                            {
                                var wasLoaded = _database != null;
                                _database = database;
                                _lastByteCount = bytes.Length;
                                _loadCount++;
                                _lastLoadedAtUtc = syncLoadedAt;
                                _lastError = null;
                                syncLoadCount = _loadCount;
                                syncNotifyIsLoadedChanged = !wasLoaded;
                                syncLoadedDatabase = database;
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        if (!inFlight.Completed)
                        {
                            inFlight.Completed = true;
                            inFlight.Dispose();
                        }

                        syncCompleted = true;
                        syncDisposed = _disposed;
                        syncCanceled = !_disposed;
                    }
                    catch (Exception ex)
                    {
                        if (!inFlight.Completed)
                        {
                            inFlight.Completed = true;
                            inFlight.Dispose();
                        }

                        syncCompleted = true;
                        syncFailedAt = _utcNow();
                        var wrapped =
                            ex is MasterDataLoadException
                                ? ex
                                : new MasterDataLoadException($"Failed to load master data '{_key}'.", ex);

                        if (_disposed)
                        {
                            syncDisposed = true;
                        }
                        else if (startGeneration != _generation)
                        {
                            syncCanceled = true;
                        }
                        else
                        {
                            _lastError = wrapped;
                            syncFailedException = wrapped;
                            syncNotifyFailed = true;
                        }
                    }
                }
            }

            if (syncCompleted)
            {
                if (syncLoadedDatabase != null)
                {
                    NotifyLoaded(
                        syncLoadedDatabase,
                        syncLoadedByteCount,
                        syncLoadCount,
                        syncLoadedAt,
                        syncNotifyIsLoadedChanged
                    );
                    return new ValueTask<TDatabase>(syncLoadedDatabase);
                }

                if (syncDisposed)
                {
                    return new ValueTask<TDatabase>(
                        Task.FromException<TDatabase>(
                            new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>))
                        )
                    );
                }

                if (syncCanceled)
                {
                    return new ValueTask<TDatabase>(
                        Task.FromCanceled<TDatabase>(new CancellationToken(canceled: true))
                    );
                }

                if (syncNotifyFailed)
                {
                    NotifyLoadFailed(syncFailedException!, syncFailedAt);
                }

                return new ValueTask<TDatabase>(Task.FromException<TDatabase>(syncFailedException!));
            }

            CancelSafely(ctsToCancel);

            if (startedAsync)
            {
                _ = ExecuteLoadAsync(sharedLoad!, pendingBytesTask);
            }

            return AwaitSharedLoadAsync(sharedLoad!, cancellationToken);
        }

        public async ValueTask ReloadUntypedAsync(CancellationToken cancellationToken = default)
        {
            _ = await ReloadAsync(cancellationToken).ConfigureAwait(false);
        }

        public void Unload()
        {
            bool wasLoaded;
            CancellationTokenSource? ctsToCancel = null;
            lock (_gate)
            {
                ThrowIfDisposedLocked();
                wasLoaded = _database != null;
                _database = null;
                _lastByteCount = 0;
                _generation++;
                if (_inFlightLoad != null)
                {
                    ctsToCancel = _inFlightLoad.BeginCancelLocked();
                    _inFlightLoad = null;
                }
            }

            CancelSafely(ctsToCancel);

            if (wasLoaded)
            {
                _logUnloaded(_logger, _key, null);
                InvokeSafely(Unloaded);
                InvokeSafely(IsLoadedChanged, false);
            }
        }

        public void Dispose()
        {
            bool wasLoaded;
            CancellationTokenSource? ctsToCancel = null;
            Action? unloadedHandlers;
            Action<bool>? isLoadedChangedHandlers;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                wasLoaded = _database != null;
                _disposed = true;
                _database = null;
                _lastByteCount = 0;
                _generation++;
                if (_inFlightLoad != null)
                {
                    ctsToCancel = _inFlightLoad.BeginCancelLocked();
                    _inFlightLoad = null;
                }

                unloadedHandlers = Unloaded;
                isLoadedChangedHandlers = IsLoadedChanged;
                Loaded = null;
                LoadFailed = null;
                Unloaded = null;
                IsLoadedChanged = null;
            }

            CancelSafely(ctsToCancel);

            if (wasLoaded)
            {
                InvokeSafely(unloadedHandlers);
                InvokeSafely(isLoadedChangedHandlers, false);
            }
        }

        private async Task ExecuteLoadAsync(InFlightLoad inFlight, ValueTask<byte[]> loadTask)
        {
            TDatabase? loadedDatabase = null;
            int loadedByteCount = 0;
            int loadCount = 0;
            DateTimeOffset loadedAt = default;
            bool committed = false;
            bool disposed = false;
            bool canceled = false;
            bool notifyIsLoadedChanged = false;
            Exception? failedException = null;
            DateTimeOffset failedAt = default;
            bool notifyFailed = false;

            try
            {
                var bytes = await loadTask.ConfigureAwait(false);
                if (bytes == null)
                {
                    throw new MasterDataLoadException($"Loader returned null bytes for '{_key}'.");
                }

                var database = _databaseFactory(bytes)
                    ?? throw new MasterDataLoadException($"Database factory returned null for '{_key}'.");

                loadedAt = _utcNow();
                loadedByteCount = bytes.Length;

                lock (_gate)
                {
                    inFlight.Completed = true;
                    if (_inFlightLoad == inFlight)
                    {
                        _inFlightLoad = null;
                    }

                    if (_disposed)
                    {
                        disposed = true;
                    }
                    else if (inFlight.Generation != _generation)
                    {
                        canceled = true;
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
                        loadedDatabase = database;
                        committed = true;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                lock (_gate)
                {
                    inFlight.Completed = true;
                    if (_inFlightLoad == inFlight)
                    {
                        _inFlightLoad = null;
                    }

                    disposed = _disposed;
                    canceled = !_disposed;
                }
            }
            catch (Exception ex)
            {
                failedAt = _utcNow();
                var wrapped =
                    ex is MasterDataLoadException
                        ? ex
                        : new MasterDataLoadException($"Failed to load master data '{_key}'.", ex);

                lock (_gate)
                {
                    inFlight.Completed = true;
                    if (_inFlightLoad == inFlight)
                    {
                        _inFlightLoad = null;
                    }

                    if (_disposed)
                    {
                        disposed = true;
                    }
                    else if (inFlight.Generation != _generation)
                    {
                        canceled = true;
                    }
                    else
                    {
                        _lastError = wrapped;
                        failedException = wrapped;
                        notifyFailed = true;
                    }
                }
            }
            finally
            {
                inFlight.Dispose();
            }

            if (committed)
            {
                NotifyLoaded(loadedDatabase!, loadedByteCount, loadCount, loadedAt, notifyIsLoadedChanged);
                inFlight.Completion.TrySetResult(loadedDatabase!);
            }
            else if (disposed)
            {
                inFlight.Completion.TrySetException(new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>)));
            }
            else if (canceled)
            {
                inFlight.Completion.TrySetCanceled();
            }
            else if (failedException != null)
            {
                if (notifyFailed)
                {
                    NotifyLoadFailed(failedException, failedAt);
                }

                inFlight.Completion.TrySetException(failedException);
            }
        }

        private void NotifyLoaded(
            TDatabase loadedDatabase,
            int loadedByteCount,
            int loadCount,
            DateTimeOffset loadedAt,
            bool notifyIsLoadedChanged
        )
        {
            _logLoaded(_logger, _key, loadedByteCount, loadCount, null);
            InvokeSafely(
                Loaded,
                new MasterDataLoadedEventArgs<TDatabase>(loadedDatabase, _key, loadedByteCount, loadCount, loadedAt)
            );
            if (notifyIsLoadedChanged)
            {
                InvokeSafely(IsLoadedChanged, true);
            }
        }

        private void NotifyLoadFailed(Exception failedException, DateTimeOffset failedAt)
        {
            _logLoadFailed(_logger, _key, failedException);
            InvokeSafely(LoadFailed, new MasterDataLoadFailedEventArgs(_key, failedException, failedAt));
        }

        private ValueTask<TDatabase> AwaitSharedLoadAsync(InFlightLoad inFlight, CancellationToken cancellationToken)
        {
            var task = inFlight.Completion.Task;
            if (task.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                return new ValueTask<TDatabase>(task);
            }

            return new ValueTask<TDatabase>(WaitWithCancellationAsync(inFlight, cancellationToken));
        }

        private async Task<TDatabase> WaitWithCancellationAsync(
            InFlightLoad inFlight,
            CancellationToken cancellationToken
        )
        {
            var task = inFlight.Completion.Task;
            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
            if (completed == cancelTcs.Task)
            {
                OnWaiterCanceled(inFlight);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(false);
        }

        private void OnWaiterCanceled(InFlightLoad inFlight)
        {
            CancellationTokenSource? ctsToCancel = null;
            lock (_gate)
            {
                inFlight.WaiterCount--;
                if (inFlight.WaiterCount <= 0 && !inFlight.Completed)
                {
                    ctsToCancel = inFlight.BeginCancelLocked();
                }
            }

            CancelSafely(ctsToCancel);
        }

        private static void CancelSafely(CancellationTokenSource? cts)
        {
            if (cts == null)
            {
                return;
            }

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The load completed and disposed the CancellationTokenSource concurrently.
            }
        }

        private void InvokeSafely(Action? handlers)
        {
            if (handlers == null)
            {
                return;
            }

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action)handler)();
                }
                catch (Exception ex)
                {
                    _logEventHandlerFailed(_logger, _key, ex);
                }
            }
        }

        private void InvokeSafely<TArg>(Action<TArg>? handlers, TArg arg)
        {
            if (handlers == null)
            {
                return;
            }

            foreach (var handler in handlers.GetInvocationList())
            {
                try
                {
                    ((Action<TArg>)handler)(arg);
                }
                catch (Exception ex)
                {
                    _logEventHandlerFailed(_logger, _key, ex);
                }
            }
        }

        private void ThrowIfDisposedLocked()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>));
            }
        }

        private sealed class InFlightLoad : IDisposable
        {
            private readonly CancellationTokenSource _cts = new();
            private bool _cancelRequested;

            public InFlightLoad(long generation)
            {
                Generation = generation;
            }

            public long Generation { get; }

            public TaskCompletionSource<TDatabase> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public CancellationToken Token => _cts.Token;

            public int WaiterCount { get; set; }

            public bool Completed { get; set; }

            public CancellationTokenSource? BeginCancelLocked()
            {
                if (_cancelRequested)
                {
                    return null;
                }

                _cancelRequested = true;
                return _cts;
            }

            public void Dispose()
            {
                _cts.Dispose();
            }
        }
    }
}
