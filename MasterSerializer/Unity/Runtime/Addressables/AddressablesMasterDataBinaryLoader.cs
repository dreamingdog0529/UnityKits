using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace UnityKits.MasterSerializer.Addressables
{
    /// <summary>
    /// Unity Addressables から <see cref="TextAsset"/> を読み込み、生バイト配列を取り出して即座にハンドルを解放するローダ。
    /// </summary>
    public sealed class AddressablesMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        public async ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Address must not be empty or whitespace.", nameof(key));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var handle = UnityEngine.AddressableAssets.Addressables.LoadAssetAsync<TextAsset>(key);
            try
            {
                var asset = await AwaitHandleAsync(handle, cancellationToken).ConfigureAwait(true);
                if (handle.Status == AsyncOperationStatus.Failed)
                {
                    throw new MasterDataLoadException(
                        $"Failed to load master data asset '{key}' from Addressables.",
                        handle.OperationException ?? new InvalidOperationException("Addressables operation failed.")
                    );
                }

                if (asset == null)
                {
                    throw new MasterDataLoadException($"Addressables returned a null TextAsset for '{key}'.");
                }

                return asset.bytes;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (MasterDataLoadException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new MasterDataLoadException($"Failed to load master data asset '{key}' from Addressables.", ex);
            }
            finally
            {
                if (handle.IsValid())
                {
                    UnityEngine.AddressableAssets.Addressables.Release(handle);
                }
            }
        }

        private static async Task<TextAsset> AwaitHandleAsync(
            AsyncOperationHandle<TextAsset> handle,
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
                ObserveUnobservedException(task);
                cancellationToken.ThrowIfCancellationRequested();
            }

            return await task.ConfigureAwait(true);
        }

        private static void ObserveUnobservedException(Task task)
        {
            if (task.IsCompleted)
            {
                _ = task.Exception;
                return;
            }

            _ = task.ContinueWith(
                static t => _ = t.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default
            );
        }
    }
}
