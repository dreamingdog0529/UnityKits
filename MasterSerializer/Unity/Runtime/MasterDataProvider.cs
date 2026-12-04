using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.MasterSerializer.Unity
{
    public sealed class MasterDataProvider<TDatabase> : IDisposable
        where TDatabase : class
    {
        static readonly Action<Microsoft.Extensions.Logging.ILogger, string, int, Exception?> _logLoaded = LoggerMessage.Define<string, int>(LogLevel.Information, new EventId(1, "MasterDataLoaded"), "Loaded master data from Addressables '{Address}' ({ByteCount} bytes).");

        readonly MasterDataRuntimeSettings _runtimeSettings;
        readonly Func<byte[], TDatabase> _databaseFactory;
        readonly ILogger<MasterDataProvider<TDatabase>> _logger;

        TDatabase? _database;
        UniTaskCompletionSource<TDatabase>? _inFlightLoad;
        bool _disposed;

        public MasterDataProvider(MasterDataRuntimeSettings settings, Func<byte[], TDatabase> databaseFactory, ILogger<MasterDataProvider<TDatabase>>? logger = null)
        {
            _runtimeSettings = settings != null ? settings : throw new ArgumentNullException(nameof(settings));
            _databaseFactory = databaseFactory ?? throw new ArgumentNullException(nameof(databaseFactory));
            _logger = logger ?? NullLogger<MasterDataProvider<TDatabase>>.Instance;
        }

        public bool IsLoaded => _database != null;

        public TDatabase Database
        {
            get
            {
                ThrowIfDisposed();
                return _database ?? throw new MasterDataLoadException($"{nameof(MasterDataProvider<TDatabase>)} has not been loaded yet.");
            }
        }

        public bool TryGetDatabase([NotNullWhen(true)] out TDatabase? database)
        {
            if (_disposed || _database == null)
            {
                database = null;
                return false;
            }

            database = _database;
            return true;
        }

        public UniTask<TDatabase> LoadAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (_database != null)
            {
                return UniTask.FromResult(_database);
            }

            if (_inFlightLoad != null)
            {
                return AwaitSharedLoadAsync(_inFlightLoad, cancellationToken);
            }

            var tcs = new UniTaskCompletionSource<TDatabase>();
            _inFlightLoad = tcs;
            _ = ExecuteLoadAsync(tcs, cancellationToken);
            return AwaitSharedLoadAsync(tcs, cancellationToken);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _database = null;
            _inFlightLoad = null;
        }

        async UniTaskVoid ExecuteLoadAsync(UniTaskCompletionSource<TDatabase> tcs, CancellationToken cancellationToken)
        {
            var address = _runtimeSettings.Address;
            var handle = Addressables.LoadAssetAsync<TextAsset>(address);
            try
            {
                var textAsset = await handle.ToUniTask(cancellationToken: cancellationToken);
                if (textAsset == null)
                {
                    throw new MasterDataLoadException($"Addressables returned a null TextAsset for '{address}'.");
                }

                var bytes = textAsset.bytes;
                var database = _databaseFactory(bytes) ?? throw new MasterDataLoadException($"Database factory returned null for '{address}'.");
                if (!_disposed)
                {
                    _database = database;
                }

                _logLoaded(_logger, address, bytes.Length, null);
                tcs.TrySetResult(database);
            }
            catch (OperationCanceledException ex)
            {
                tcs.TrySetCanceled(ex.CancellationToken);
            }
            catch (MasterDataLoadException ex)
            {
                tcs.TrySetException(ex);
            }
            catch (Exception ex)
            {
                var failed = handle.IsValid() && handle.Status == AsyncOperationStatus.Failed;
                if (failed)
                {
                    tcs.TrySetException(new MasterDataLoadException($"Failed to load master data asset '{address}'.", ex));
                }
                else
                {
                    tcs.TrySetException(ex);
                }
            }
            finally
            {
                if (_inFlightLoad == tcs)
                {
                    _inFlightLoad = null;
                }

                // Release immediately once the database is materialized so the raw TextAsset bytes are not kept twice.
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }
        }

        static async UniTask<TDatabase> AwaitSharedLoadAsync(UniTaskCompletionSource<TDatabase> tcs, CancellationToken cancellationToken)
        {
            if (!cancellationToken.CanBeCanceled)
            {
                return await tcs.Task;
            }

            return await tcs.Task.AttachExternalCancellation(cancellationToken);
        }

        void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(MasterDataProvider<TDatabase>));
            }
        }
    }
}
