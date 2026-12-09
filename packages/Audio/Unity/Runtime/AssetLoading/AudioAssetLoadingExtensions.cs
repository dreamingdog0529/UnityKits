using System;
using UnityKits.AssetLoading;

namespace UnityKits.Audio.AssetLoading
{
    public static class AudioAssetLoadingExtensions
    {
        public static AssetLoadingAudioResourceLoader AsAudioResourceLoader(this IAssetLoader assetLoader)
        {
            if (assetLoader is null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            return new AssetLoadingAudioResourceLoader(assetLoader);
        }

        public static UnityAudioBuilder<TChannels> CreateAudio<TChannels>(this IAssetLoader assetLoader)
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            if (assetLoader is null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            return UnityAudio.Create<TChannels>(new AssetLoadingAudioResourceLoader(assetLoader));
        }
    }
}
