using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace UnityKits.MasterSerializer.Unity
{
    /// <summary>
    /// <see cref="Resources.LoadAsync{T}(string)"/> を用いてバイナリを読み込むローダ。
    /// </summary>
    public sealed class ResourcesMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Resource path must not be empty or whitespace.", nameof(key));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var request = Resources.LoadAsync<TextAsset>(key);
            if (request.isDone)
            {
                return new ValueTask<byte[]>(ExtractAndUnload(request, key));
            }

            return new ValueTask<byte[]>(AwaitRequestAsync(request, key, cancellationToken));
        }

        private static async Task<byte[]> AwaitRequestAsync(
            ResourceRequest request,
            string key,
            CancellationToken cancellationToken
        )
        {
            var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = cancellationToken.Register(
                static state => ((TaskCompletionSource<byte[]>)state!).TrySetCanceled(),
                tcs
            );

            request.completed += _ =>
            {
                if (cancellationToken.IsCancellationRequested || tcs.Task.IsCompleted)
                {
                    if (request.asset is TextAsset canceledAsset)
                    {
                        Resources.UnloadAsset(canceledAsset);
                    }

                    return;
                }

                try
                {
                    var bytes = ExtractAndUnload(request, key);
                    tcs.TrySetResult(bytes);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };

            return await tcs.Task.ConfigureAwait(false);
        }

        private static byte[] ExtractAndUnload(ResourceRequest request, string key)
        {
            var asset = request.asset as TextAsset;
            if (asset == null)
            {
                throw new MasterDataLoadException($"Resources.LoadAsync<TextAsset> returned null for '{key}'.");
            }

            var bytes = asset.bytes;
            Resources.UnloadAsset(asset);
            return bytes;
        }
    }
}
