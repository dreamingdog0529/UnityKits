using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.AssetLoading
{
    public sealed class AssetLoadingAudioClipLoader : IAudioClipLoader
    {
        private readonly IAssetLoader _assetLoader;

        public AssetLoadingAudioClipLoader(IAssetLoader assetLoader)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
        }

        public async ValueTask<AudioClipLease> LoadAsync(string address, CancellationToken cancellationToken = default)
        {
            var lease = await _assetLoader.LoadAsync<AudioClip>(address, cancellationToken);
            return new AudioClipLease(lease.Asset, lease);
        }
    }
}
