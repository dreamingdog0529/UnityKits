using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MasterMemory;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.MasterSheet.Unity
{
    /// <summary>
    /// Holds the loaded master data database and loads it via Addressables. This is a plain class
    /// rather than an auto-run DI startup hook, because many DI containers run multiple registered
    /// startup hooks concurrently without awaiting each other; call <see cref="LoadAsync"/> explicitly
    /// from your app's entry point to guarantee it completes before the first scene transition.
    /// </summary>
    public sealed class MasterDataProvider<TDatabase>
        where TDatabase : MemoryDatabaseBase
    {
        readonly MasterDataRuntimeSettings _runtimeSettings;
        readonly Func<byte[], TDatabase> _databaseFactory;

        TDatabase? _database;

        public MasterDataProvider(MasterDataRuntimeSettings runtimeSettings, Func<byte[], TDatabase> databaseFactory)
        {
            _runtimeSettings = runtimeSettings != null ? runtimeSettings : throw new ArgumentNullException(nameof(runtimeSettings));
            _databaseFactory = databaseFactory ?? throw new ArgumentNullException(nameof(databaseFactory));
        }

        public TDatabase Database => _database ?? throw new InvalidOperationException($"{nameof(MasterDataProvider<TDatabase>)} has not been initialized yet.");

        public void Initialize(TDatabase database)
        {
            _database = database;
        }

        public async UniTask LoadAsync(CancellationToken cancellationToken)
        {
            var address = _runtimeSettings.Address;
            var handle = Addressables.LoadAssetAsync<TextAsset>(address);
            TextAsset textAsset;
            try
            {
                textAsset = await handle.ToUniTask(cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                var failed = handle.Status == AsyncOperationStatus.Failed;
                Addressables.Release(handle);

                if (failed)
                {
                    throw new MasterDataLoadException($"Failed to load master data asset '{address}'.", ex);
                }

                throw;
            }

            // The handle is held for the app's lifetime, so it is intentionally not released here.
            Initialize(_databaseFactory(textAsset.bytes));
        }
    }
}
