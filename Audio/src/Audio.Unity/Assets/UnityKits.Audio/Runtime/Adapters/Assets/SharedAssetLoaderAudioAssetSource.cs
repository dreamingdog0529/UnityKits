#nullable enable
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio.Adapters
{
    /// <summary>
    /// Assets パッケージの共有ローダを <see cref="IAudioAssetSource"/> として使うためのアダプタ。
    /// Assets パッケージが無い環境では、このアセンブリ自体が有効にならない。
    /// </summary>
    public sealed class SharedAssetLoaderAudioAssetSource : IAudioAssetSource
    {
        private readonly ISharedAssetLoader _loader;

        public SharedAssetLoaderAudioAssetSource(ISharedAssetLoader loader)
        {
            if (loader is null)
                throw new ArgumentNullException(nameof(loader));
            _loader = loader;
        }

        public async UniTask<IAudioClipLease> AcquireAsync(string address, CancellationToken cancellation = default)
        {
            var lease = await _loader.AcquireAsync<AudioClip>(address, cancellation);
            return new ClipLease(lease);
        }

        private sealed class ClipLease : IAudioClipLease
        {
            private IAssetLease<AudioClip>? _lease;

            public ClipLease(IAssetLease<AudioClip> lease)
            {
                _lease = lease;
            }

            public AudioClip Clip
            {
                get
                {
                    if (_lease is not { } lease)
                        throw new ObjectDisposedException(nameof(ClipLease));
                    return lease.Asset;
                }
            }

            public void Dispose()
            {
                _lease?.Dispose();
                _lease = null;
            }
        }
    }
}
