using System.Collections.Generic;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio.Tests
{
    internal static class AudioTestHost
    {
        private const int SePoolSize = 8;

        public static AudioService Create(IAssetLoader loader, out GameObject host)
        {
            host = new GameObject("UnityKits.Audio.Tests");
            var bgmSource = host.AddComponent<AudioSource>();
            var seSources = new List<AudioSource>();
            for (var i = 0; i < SePoolSize; i++)
            {
                seSources.Add(host.AddComponent<AudioSource>());
            }
            return new AudioService(loader, bgmSource, seSources);
        }

        public static AudioChannelNode CreateChannel() => new StandaloneChannel();

        private sealed class StandaloneChannel : AudioChannelNode { }
    }
}
