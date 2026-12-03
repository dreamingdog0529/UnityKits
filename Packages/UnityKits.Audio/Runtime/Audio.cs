using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityKits.Assets;

namespace UnityKits.Audio
{
    // チャンネル定義を結び付けた音の入口。チャンネルの音量とミュートは Channels の入れ子経由で操作し、再生は音源定義を指定してこの入口から行う。AudioSource 群の置き場は入口が自分で用意するため、ホストを別に定義する必要はない
    public sealed class Audio<TChannels> : IDisposable
        where TChannels : class, new()
    {
        private readonly IAudioService _service;
        private readonly bool _ownsService;
        private readonly GameObject? _ownedHost;
        private readonly IReadOnlyList<AudioChannelNode> _allChannels;

        public Audio(IAssetLoader loader)
        {
            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            _ownedHost = new GameObject("UnityKits.Audio");
            _service = new AudioService(loader, _ownedHost);
            _ownsService = true;
            Channels = new TChannels();
            _allChannels = BindChannels();
        }

        public Audio(IAudioService service)
        {
            _service = service ?? throw new ArgumentNullException(nameof(service));
            _ownsService = false;
            Channels = new TChannels();
            _allChannels = BindChannels();
        }

        public TChannels Channels { get; }

        public IAudioService Service => _service;

        public AudioDefinitionRegistry Definitions { get; } = new AudioDefinitionRegistry();

        public IReadOnlyList<AudioChannelNode> AllChannels => _allChannels;

        public bool TryFind(string path, out AudioChannelNode channel) => AudioChannelTree.TryFind(_allChannels, path, out channel);

        public UniTask PlayAsync(AudioDefinition definition, CancellationToken cancellation = default) => _service.PlayAsync(definition, cancellation);

        public void Dispose()
        {
            if (_ownsService && _service is IDisposable disposable)
            {
                disposable.Dispose();
            }

            if (_ownedHost != null)
            {
                UnityEngine.Object.Destroy(_ownedHost);
            }
        }

        private IReadOnlyList<AudioChannelNode> BindChannels() => AudioChannelTree.Bind(Channels, node =>
            {
                node.BindState(_service.GetChannel(node));
                node.BindPlayback(_service.GetPlayback(node));
            });
    }
}
