#nullable enable
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.Assets
{
    /// <summary>Addressables で実ロードを行う <see cref="IAssetBackend"/> の実装</summary>
    public sealed class AddressablesAssetBackend : IAssetBackend
    {
        public async UniTask<IAssetHandle> LoadAsync<T>(string address, CancellationToken cancellation)
            where T : UnityEngine.Object
        {
            var handle = Addressables.LoadAssetAsync<T>(address);
            try
            {
                var asset = await handle.ToUniTask(cancellationToken: cancellation);
                return new Handle<T>(handle, asset);
            }
            catch
            {
                if (handle.IsValid())
                    Addressables.Release(handle);
                throw;
            }
        }

        private sealed class Handle<T> : IAssetHandle
            where T : UnityEngine.Object
        {
            private AsyncOperationHandle<T>? _handle;

            public Handle(AsyncOperationHandle<T> handle, T asset)
            {
                _handle = handle;
                Asset = asset;
            }

            public UnityEngine.Object Asset { get; }

            public void Dispose()
            {
                if (_handle is not { } handle)
                    return;

                _handle = null;
                if (handle.IsValid())
                    Addressables.Release(handle);
            }
        }
    }
}
