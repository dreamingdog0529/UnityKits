using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MasterMemory;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace MasterSheet.Unity
{
    /// <summary>
    /// Loads the master data binary (<typeparamref name="TDatabase"/>) via Addressables and sets it on
    /// <see cref="MasterDataProvider{TDatabase}"/>. This is a plain class rather than an auto-run DI
    /// startup hook, because many DI containers run multiple registered startup hooks concurrently
    /// without awaiting each other; call <see cref="LoadAsync"/> explicitly from your app's entry point
    /// to guarantee it completes before the first scene transition.
    /// </summary>
    public sealed class MasterDataInitializer<TDatabase>
        where TDatabase : MemoryDatabaseBase
    {
        readonly MasterDataProvider<TDatabase> _provider;
        readonly MasterDataRuntimeSettings _runtimeSettings;
        readonly Func<byte[], TDatabase> _databaseFactory;

        public MasterDataInitializer(
            MasterDataProvider<TDatabase> provider,
            MasterDataRuntimeSettings runtimeSettings,
            Func<byte[], TDatabase> databaseFactory
        )
        {
            _provider = provider;
            _runtimeSettings = runtimeSettings;
            _databaseFactory = databaseFactory
                ?? throw new ArgumentNullException(nameof(databaseFactory));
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
                    throw new MasterDataLoadException(
                        $"Failed to load master data asset '{address}'.",
                        ex
                    );
                }

                throw;
            }

            // The handle is held for the app's lifetime, so it is intentionally not released here.
            _provider.Initialize(_databaseFactory(textAsset.bytes));
        }
    }
}
