using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Audio;
using UnityKits.AssetLoading;

namespace UnityKits.Audio.AssetLoading
{
    public sealed class AssetLoadingAudioResourceLoader : IAudioResourceLoader
    {
        private readonly IAssetLoader _assetLoader;

        public AssetLoadingAudioResourceLoader(IAssetLoader assetLoader)
        {
            _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
        }

        public async ValueTask<AudioResourceLease> LoadAsync(
            string address,
            CancellationToken cancellationToken = default
        )
        {
            var lease = await _assetLoader.LoadAsync<AudioResource>(address, cancellationToken);
            try
            {
                return new AudioResourceLease(lease.Asset, lease);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
    }
}
