using System;
using System.Collections.Generic;
using Godot;
using Microsoft.Extensions.Logging;

namespace UnityKits.Audio.Godot
{
    /// <summary>
    /// Godot 向け <see cref="Audio{TChannels}"/> 構築のエントリポイント。
    /// </summary>
    public static class GodotAudio
    {
        /// <summary>
        /// 指定した親ノード配下で動作する <see cref="GodotAudioBuilder{TChannels}"/> を生成する。
        /// </summary>
        public static GodotAudioBuilder<TChannels> Create<TChannels>(
            Node parent,
            IGodotAudioStreamLoader? streamLoader = null
        )
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            ArgumentNullException.ThrowIfNull(parent);
            return new GodotAudioBuilder<TChannels>(parent, streamLoader ?? GodotResourceAudioStreamLoader.Shared);
        }
    }

    /// <summary>
    /// Godot 再生バックエンドを備えた <see cref="Audio{TChannels}"/> を構成するビルダー。
    /// </summary>
    public sealed class GodotAudioBuilder<TChannels>
        where TChannels : AudioChannel, IAudioChannelSet, new()
    {
        private readonly Node _parent;
        private IGodotAudioStreamLoader _streamLoader;
        private readonly AudioOptions _options = new();
        private readonly List<(Func<TChannels, AudioChannel> Selector, StringName? Bus)> _busBindings = new();
        private readonly List<Action<Audio<TChannels>>> _configurers = new();
        private ILogger? _logger;
        private IAudioPositionSource? _listenerPositionSource;

        internal GodotAudioBuilder(Node parent, IGodotAudioStreamLoader streamLoader)
        {
            _parent = parent;
            _streamLoader = streamLoader;
        }

        /// <summary>
        /// 音声ストリームの読み込みに使用するローダを設定する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithStreamLoader(IGodotAudioStreamLoader? streamLoader)
        {
            _streamLoader = streamLoader ?? GodotResourceAudioStreamLoader.Shared;
            return this;
        }

        /// <summary>
        /// <see cref="AudioOptions"/> の設定値を反映する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithOptions(AudioOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            _options.PooledSourceCount = options.PooledSourceCount;
            _options.DontDestroyOnLoad = options.DontDestroyOnLoad;
            return this;
        }

        /// <summary>
        /// 重複再生用ボイスプールの上限数を指定する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithPooledSourceCount(int pooledSourceCount)
        {
            _options.PooledSourceCount = pooledSourceCount;
            return this;
        }

        /// <summary>
        /// 指定チャネルと子孫チャネルへ割り当てる Godot オーディオバスを登録する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithBus(Func<TChannels, AudioChannel> channelSelector, StringName? bus)
        {
            ArgumentNullException.ThrowIfNull(channelSelector);
            _busBindings.Add((channelSelector, bus));
            return this;
        }

        /// <summary>
        /// 診断ログの出力先ロガーを設定する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithLogger(ILogger? logger)
        {
            _logger = logger;
            return this;
        }

        /// <summary>
        /// 距離ベースボイス奪取の基準となるリスナー位置ソースを設定する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithListenerPositionSource(IAudioPositionSource? listenerPositionSource)
        {
            _listenerPositionSource = listenerPositionSource;
            return this;
        }

        /// <summary>
        /// 距離ベースボイス奪取の基準となるリスナー <see cref="Node3D"/> を設定する。
        /// </summary>
        public GodotAudioBuilder<TChannels> WithListenerNode(Node3D? listenerNode)
        {
            _listenerPositionSource = listenerNode is not null ? new Node3DPositionSource(listenerNode) : null;
            return this;
        }

        /// <summary>
        /// 構築直後に <see cref="Audio{TChannels}"/> へ適用する追加設定を登録する。
        /// </summary>
        public GodotAudioBuilder<TChannels> Configure(Action<Audio<TChannels>> configure)
        {
            ArgumentNullException.ThrowIfNull(configure);
            _configurers.Add(configure);
            return this;
        }

        /// <summary>
        /// Godot 再生バックエンドを接続した <see cref="Audio{TChannels}"/> を構築する。
        /// </summary>
        public Audio<TChannels> Build()
        {
            var backend = new GodotAudioBackend(
                _parent,
                _streamLoader,
                _options,
                logger: _logger,
                listenerPositionSource: _listenerPositionSource
            );

            Audio<TChannels>? audio = null;
            try
            {
                audio = new Audio<TChannels>(backend);

                for (var i = 0; i < _busBindings.Count; i++)
                {
                    var (selector, bus) = _busBindings[i];
                    var channel = selector(audio.Channels);
                    if (channel is not null)
                    {
                        backend.SetBus(channel, bus);
                    }
                }

                for (var i = 0; i < _configurers.Count; i++)
                {
                    _configurers[i](audio);
                }

                return audio;
            }
            catch
            {
                if (audio is not null)
                {
                    audio.Dispose();
                }
                else
                {
                    backend.Dispose();
                }

                throw;
            }
        }
    }
}
