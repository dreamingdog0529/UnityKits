using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.Audio;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    public static class UnityAudio
    {
        public static UnityAudioBuilder<TChannels> Create<TChannels>(IAudioResourceLoader resourceLoader)
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            if (resourceLoader is null)
            {
                throw new ArgumentNullException(nameof(resourceLoader));
            }

            return new UnityAudioBuilder<TChannels>(resourceLoader);
        }
    }

    public sealed class UnityAudioBuilder<TChannels>
        where TChannels : AudioChannel, IAudioChannelSet, new()
    {
        private readonly IAudioResourceLoader _resourceLoader;
        private readonly AudioOptions _options = new();
        private readonly List<(Func<TChannels, AudioChannel> Selector, AudioMixerGroup? Group)> _mixerBindings = new();
        private readonly List<Action<Audio<TChannels>>> _configurers = new();
        private ILogger? _logger;
        private IAudioPositionSource? _listenerPositionSource;

        internal UnityAudioBuilder(IAudioResourceLoader resourceLoader)
        {
            _resourceLoader = resourceLoader;
        }

        public UnityAudioBuilder<TChannels> WithOptions(AudioOptions options)
        {
            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            _options.PooledSourceCount = options.PooledSourceCount;
            _options.DontDestroyOnLoad = options.DontDestroyOnLoad;
            return this;
        }

        public UnityAudioBuilder<TChannels> WithPooledSourceCount(int pooledSourceCount)
        {
            _options.PooledSourceCount = pooledSourceCount;
            return this;
        }

        public UnityAudioBuilder<TChannels> WithDontDestroyOnLoad(bool dontDestroyOnLoad = true)
        {
            _options.DontDestroyOnLoad = dontDestroyOnLoad;
            return this;
        }

        public UnityAudioBuilder<TChannels> WithMixerGroup(
            Func<TChannels, AudioChannel> channelSelector,
            AudioMixerGroup? mixerGroup
        )
        {
            if (channelSelector is null)
            {
                throw new ArgumentNullException(nameof(channelSelector));
            }

            _mixerBindings.Add((channelSelector, mixerGroup));
            return this;
        }

        public UnityAudioBuilder<TChannels> WithLogger(ILogger? logger)
        {
            _logger = logger;
            return this;
        }

        public UnityAudioBuilder<TChannels> WithListenerPositionSource(IAudioPositionSource? listenerPositionSource)
        {
            _listenerPositionSource = listenerPositionSource;
            return this;
        }

        public UnityAudioBuilder<TChannels> WithListenerTransform(Transform? listenerTransform)
        {
            _listenerPositionSource = listenerTransform != null ? new TransformPositionSource(listenerTransform) : null;
            return this;
        }

        public UnityAudioBuilder<TChannels> Configure(Action<Audio<TChannels>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _configurers.Add(configure);
            return this;
        }

        public Audio<TChannels> Build()
        {
            var backend = new UnityAudioBackend(
                _resourceLoader,
                _options,
                logger: _logger,
                listenerPositionSource: _listenerPositionSource
            );
            Audio<TChannels>? audio = null;
            try
            {
                audio = new Audio<TChannels>(backend);

                for (var i = 0; i < _mixerBindings.Count; i++)
                {
                    var (selector, group) = _mixerBindings[i];
                    var channel = selector(audio.Channels);
                    if (channel is not null)
                    {
                        backend.SetMixerGroup(channel, group);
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
