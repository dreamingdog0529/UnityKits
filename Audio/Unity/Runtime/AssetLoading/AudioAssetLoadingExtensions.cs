using System;
using UnityKits.AssetLoading;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.AssetLoading
{
    public static class AudioAssetLoadingExtensions
    {
        public static AssetLoadingAudioClipLoader AsAudioClipLoader(this AssetLoader assetLoader)
        {
            if (assetLoader is null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            return new AssetLoadingAudioClipLoader(assetLoader);
        }

        public static UnityAudioBuilder<TChannels> CreateAudio<TChannels>(this AssetLoader assetLoader)
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            if (assetLoader is null)
            {
                throw new ArgumentNullException(nameof(assetLoader));
            }

            return UnityAudio.Create<TChannels>(new AssetLoadingAudioClipLoader(assetLoader));
        }
    }
}
