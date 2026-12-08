using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.AssetLoading
{
    /// <summary>
    /// Unity Addressables を用いてアセットを読み込む標準バックエンド。
    /// </summary>
    public sealed class AddressablesAssetBackend : IAssetBackend
    {
        public static AddressablesAssetBackend Default { get; } = new();

        public AddressablesAssetBackend() { }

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
            var releaser = new HandleReleaser<T>(handle);
            try
            {
                var asset = await AwaitHandleAsync(handle, cancellationToken).ConfigureAwait(true);
                if (handle.Status != AsyncOperationStatus.Succeeded)
                {
                    throw handle.OperationException
                        ?? new InvalidOperationException($"Addressables failed to load asset for address '{address}'.");
                }

                if (asset is null || IsUnityNull(asset))
                {
                    throw new InvalidOperationException($"Addressables returned a null asset for address '{address}'.");
                }

                return new LoadedAsset<T>(asset, releaser.Release);
            }
            catch
            {
                releaser.Release();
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
                ObserveFault(task);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(true);
        }

        private static void ObserveFault(Task task)
        {
            if (task.IsFaulted)
            {
                _ = task.Exception;
                return;
            }

            if (!task.IsCompleted)
            {
                _ = task.ContinueWith(
                    static faulted => _ = faulted.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );
            }
        }

        private sealed class HandleReleaser<T>
        {
            private readonly AsyncOperationHandle<T> _handle;
            private int _released;

            public HandleReleaser(AsyncOperationHandle<T> handle)
            {
                _handle = handle;
            }

            public void Release()
            {
                if (Interlocked.Exchange(ref _released, 1) != 0)
                {
                    return;
                }

                if (_handle.IsValid())
                {
                    UnityEngine.AddressableAssets.Addressables.Release(_handle);
                }
            }
        }
    }
}
