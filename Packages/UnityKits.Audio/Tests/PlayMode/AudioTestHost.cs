using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio.Tests
{
    internal static class AudioTestHost
    {
        public static AudioService Create(IAssetLoader loader, out GameObject host)
        {
            host = new GameObject("UnityKits.Audio.Tests");
            return new AudioService(loader, host);
        }

        public static AudioChannelNode CreateChannel() => new StandaloneChannel();

        public static AudioSource? FindSourceWithClip(GameObject host, AudioClip? clip)
        {
            foreach (var source in host.GetComponents<AudioSource>())
            {
                if (source.clip == clip)
                {
                    return source;
                }
            }

            return null;
        }

        private sealed class StandaloneChannel : AudioChannelNode { }
    }
}
