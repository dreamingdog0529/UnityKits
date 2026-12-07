using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.AssetLoading.Addressables
{
    /// <summary>
    /// Unity Addressables を用いてアセットを読み込む標準バックエンド。
    /// </summary>
    public sealed class AddressablesAssetBackend : IAssetBackend
    {
        public static AddressablesAssetBackend Default { get; } = new();

        public AddressablesAssetBackend() { }

        /// <summary>
        /// <see cref="Default"/> と Unity 破棄オブジェクト判定を備えた <see cref="AssetLoaderBuilder"/> を生成する。
        /// </summary>
        public static AssetLoaderBuilder CreateLoader()
        {
            return AssetLoader.Create(Default).WithNullAssetPredicate(IsUnityNull);
        }

        public async ValueTask<LoadedAsset<T>> LoadAsync<T>(
            string address,
            CancellationToken cancellationToken = default
        )
            where T : class
        {
            if (address is null)
            {
                throw new ArgumentNullException(nameof(address));
            }

            if (string.IsNullOrWhiteSpace(address))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(address));
            }

            cancellationToken.ThrowIfCancellationRequested();

            var handle = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<T>(address);
            try
            {
                var asset = await AwaitHandleAsync(handle, cancellationToken).ConfigureAwait(true);
                if (handle.Status == AsyncOperationStatus.Failed)
                {
                    throw handle.OperationException
                        ?? new InvalidOperationException($"Addressables failed to load asset for address '{address}'.");
                }

                if (asset is null || IsUnityNull(asset))
                {
                    throw new InvalidOperationException($"Addressables returned a null asset for address '{address}'.");
                }

                return new LoadedAsset<T>(asset, () => ReleaseHandle(handle));
            }
            catch
            {
                ReleaseHandle(handle);
                throw;
            }
        }

        public static bool IsUnityNull(object asset)
        {
            return asset is UnityEngine.Object unityObject && unityObject == null;
        }

        private static async Task<T> AwaitHandleAsync<T>(
            AsyncOperationHandle<T> handle,
            CancellationToken cancellationToken
        )
        {
            var task = handle.Task;
            if (task.IsCompleted || !cancellationToken.CanBeCanceled)
            {
                return await task.ConfigureAwait(true);
            }

            var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<bool>)state!).TrySetResult(true),
                cancelTcs
            );

            var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(true);
            if (completed == cancelTcs.Task)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(true);
        }

        private static void ReleaseHandle<T>(AsyncOperationHandle<T> handle)
        {
            if (handle.IsValid())
            {
                UnityEngine.AddressableAssets.Addressables.Release(handle);
            }
        }
    }
}
