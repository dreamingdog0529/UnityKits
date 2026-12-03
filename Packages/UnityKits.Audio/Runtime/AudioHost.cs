using System.Collections.Generic;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio
{
    // AudioService が使う AudioSource 群の置き場。チャンネルは再生資源を持たないため、ホストはチャンネル定義に依存せず、BGM 用の単一ソースと SE 用のプールだけを用意する
    public sealed class AudioHost : MonoBehaviour
    {
        public const int DefaultSeSourceCount = 8;

        [SerializeField]
        private int _seSourceCount = DefaultSeSourceCount;

        public AudioSource BgmSource { get; private set; } = null!;

        public IReadOnlyList<AudioSource> SeSources { get; private set; } = null!;

        private void Awake()
        {
            BgmSource = gameObject.AddComponent<AudioSource>();
            var sources = new List<AudioSource>(_seSourceCount);
            for (var i = 0; i < _seSourceCount; i++)
            {
                sources.Add(gameObject.AddComponent<AudioSource>());
            }

            SeSources = sources;
        }

        public AudioService CreateService(IAssetLoader loader) => new AudioService(loader, BgmSource, SeSources);

        public Audio<TChannels> CreateAudio<TChannels>(IAssetLoader loader)
            where TChannels : class, new() => Audio<TChannels>.CreateOwned(CreateService(loader));
    }
}
