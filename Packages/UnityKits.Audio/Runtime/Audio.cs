using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;
using UnityKits.Assets;
using UnityKits.Foundation.Channels;

namespace UnityKits.Audio
{
    // チャンネル定義を結び付けた音の入口。チャンネルの音量とミュートは Channels の入れ子経由で操作し、再生はチャンネルを指定してこの入口から行う
    public sealed class Audio<TChannels> : IDisposable
        where TChannels : class, new()
    {
        private readonly IAudioService _service;
        private readonly bool _ownsService;
        private readonly IReadOnlyList<AudioChannelNode> _allChannels;

        public Audio(IAssetLoader loader, AudioSource bgmSource, IReadOnlyList<AudioSource> seSources)
            : this(new AudioService(loader, bgmSource, seSources), ownsService: true) { }

        public Audio(IAudioService service)
            : this(service, ownsService: false) { }

        internal static Audio<TChannels> CreateOwned(IAudioService service) => new Audio<TChannels>(service, ownsService: true);

        private Audio(IAudioService service, bool ownsService)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _ownsService = ownsService;
            Channels = new TChannels();
            _allChannels = ChannelTree.Bind<AudioChannelNode>(Channels, node => node.BindState(_service.GetChannel(node)));
        }

        public TChannels Channels { get; }

        public IAudioService Service => _service;

        public IReadOnlyList<AudioChannelNode> AllChannels => _allChannels;

        public ReadOnlyReactiveProperty<AudioClip?> CurrentBgmClip => _service.CurrentBgmClip;

        public ReadOnlyReactiveProperty<bool> IsBgmPlaying => _service.IsBgmPlaying;

        public ReadOnlyReactiveProperty<bool> IsSePlaying => _service.IsSePlaying;

        public Observable<AudioClip> BgmPlayed => _service.BgmPlayed;

        public Observable<AudioClip> SePlayed => _service.SePlayed;

        public bool TryFind(string path, out AudioChannelNode channel) => ChannelTree.TryFind(_allChannels, path, out channel);

        public UniTask PlayBgmAsync(IAudioChannel channel, string address, CancellationToken cancellation = default) => _service.PlayBgmAsync(channel, address, cancellation);

        public void StopBgm() => _service.StopBgm();

        public UniTask PlaySeAsync(IAudioChannel channel, string address, CancellationToken cancellation = default) => _service.PlaySeAsync(channel, address, cancellation);

        public void Dispose()
        {
            if (_ownsService && _service is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}
