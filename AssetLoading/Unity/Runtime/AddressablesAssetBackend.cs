using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.AssetLoading
{
    public sealed class AddressablesAssetBackend : IAssetBackend
    {
        public static AddressablesAssetBackend Default { get; } = new();

        public AddressablesAssetBackend() { }

        public async UniTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
            where T : UnityEngine.Object
        {
            cancellationToken.ThrowIfCancellationRequested();

            var handle = Addressables.LoadAssetAsync<T>(address);
            try
            {
                var asset = await handle.ToUniTask(cancellationToken: cancellationToken);
                if (asset == null)
                    throw new InvalidOperationException($"Addressables returned a null asset for address '{address}'.");

                return new LoadedAsset<T>(asset, () => ReleaseHandle(handle));
            }
            catch
            {
                ReleaseHandle(handle);
                throw;
            }
        }

        private static void ReleaseHandle<T>(AsyncOperationHandle<T> handle)
            where T : UnityEngine.Object
        {
            if (handle.IsValid())
                Addressables.Release(handle);
        }
    }
}
