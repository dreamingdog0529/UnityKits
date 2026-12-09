using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.Audio;
using VContainer;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    public static class AudioVContainerExtensions
    {
        public static AudioRegistrationBuilder<TChannels> RegisterAudio<TChannels>(
            this IContainerBuilder builder,
            Func<IObjectResolver, IAudioResourceLoader>? resourceLoaderFactory = null
        )
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new AudioRegistrationOptions<TChannels>(resourceLoaderFactory);

            builder
                .Register(
                    resolver =>
                    {
                        try
                        {
                            var resourceLoader = options.ResolveResourceLoader(resolver);
                            var logger = options.ResolveLogger(resolver);
                            var audioBuilder = UnityAudio
                                .Create<TChannels>(resourceLoader)
                                .WithOptions(options.AudioOptions)
                                .WithLogger(logger);

                            options.ApplyTo(audioBuilder);
                            return audioBuilder.Build();
                        }
                        finally
                        {
                            options.Clear();
                        }
                    },
                    Lifetime.Singleton
                )
                .AsSelf()
                .As<IAudio<TChannels>>();

            builder.Register(resolver => resolver.Resolve<Audio<TChannels>>().Channels, Lifetime.Singleton);

            return new AudioRegistrationBuilder<TChannels>(options);
        }
    }

    public sealed class AudioRegistrationBuilder<TChannels>
        where TChannels : AudioChannel, IAudioChannelSet, new()
    {
        private readonly AudioRegistrationOptions<TChannels> _options;

        internal AudioRegistrationBuilder(AudioRegistrationOptions<TChannels> options)
        {
            _options = options;
        }

        public AudioRegistrationBuilder<TChannels> WithPooledSourceCount(int pooledSourceCount)
        {
            _options.AudioOptions.PooledSourceCount = pooledSourceCount;
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithDontDestroyOnLoad(bool dontDestroyOnLoad = true)
        {
            _options.AudioOptions.DontDestroyOnLoad = dontDestroyOnLoad;
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithResourceLoader(IAudioResourceLoader resourceLoader)
        {
            if (resourceLoader is null)
            {
                throw new ArgumentNullException(nameof(resourceLoader));
            }

            _options.SetResourceLoaderFactory(_ => resourceLoader);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithResourceLoader(
            Func<IObjectResolver, IAudioResourceLoader> factory
        )
        {
            if (factory is null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            _options.SetResourceLoaderFactory(factory);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithListenerPositionSource(
            IAudioPositionSource? listenerPositionSource
        )
        {
            _options.SetListenerPositionSource(listenerPositionSource);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithListenerTransform(Transform? listenerTransform)
        {
            _options.SetListenerPositionSource(
                listenerTransform != null ? new TransformPositionSource(listenerTransform) : null
            );
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithMixerGroup(
            Func<TChannels, AudioChannel> channelSelector,
            AudioMixerGroup? mixerGroup
        )
        {
            if (channelSelector is null)
            {
                throw new ArgumentNullException(nameof(channelSelector));
            }

            _options.AddMixerGroup(channelSelector, mixerGroup);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithLogger(ILogger? logger)
        {
            _options.SetLogger(logger);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> Configure(Action<Audio<TChannels>> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class AudioRegistrationOptions<TChannels>
        where TChannels : AudioChannel, IAudioChannelSet, new()
    {
        private Func<IObjectResolver, IAudioResourceLoader>? _resourceLoaderFactory;
        private List<(Func<TChannels, AudioChannel> Selector, AudioMixerGroup? Group)>? _mixerGroups;
        private List<Action<Audio<TChannels>>>? _configurers;
        private ILogger? _explicitLogger;
        private IAudioPositionSource? _listenerPositionSource;
        private bool _hasExplicitLogger;

        public AudioRegistrationOptions(Func<IObjectResolver, IAudioResourceLoader>? resourceLoaderFactory)
        {
            _resourceLoaderFactory = resourceLoaderFactory;
        }

        public AudioOptions AudioOptions { get; } = new();

        public void SetResourceLoaderFactory(Func<IObjectResolver, IAudioResourceLoader> factory)
        {
            _resourceLoaderFactory = factory;
        }

        public void SetListenerPositionSource(IAudioPositionSource? listenerPositionSource)
        {
            _listenerPositionSource = listenerPositionSource;
        }

        public void SetLogger(ILogger? logger)
        {
            _explicitLogger = logger;
            _hasExplicitLogger = true;
        }

        public void AddMixerGroup(Func<TChannels, AudioChannel> selector, AudioMixerGroup? group)
        {
            _mixerGroups ??= new List<(Func<TChannels, AudioChannel>, AudioMixerGroup?)>(4);
            _mixerGroups.Add((selector, group));
        }

        public void AddConfigure(Action<Audio<TChannels>> configure)
        {
            _configurers ??= new List<Action<Audio<TChannels>>>(2);
            _configurers.Add(configure);
        }

        public IAudioResourceLoader ResolveResourceLoader(IObjectResolver resolver)
        {
            if (_resourceLoaderFactory is not null)
            {
                return _resourceLoaderFactory(resolver);
            }

            return resolver.Resolve<IAudioResourceLoader>();
        }

        public ILogger? ResolveLogger(IObjectResolver resolver)
        {
            if (_hasExplicitLogger)
            {
                return _explicitLogger;
            }

            if (resolver.TryResolve<ILogger<Audio<TChannels>>>(out var typedLogger))
            {
                return typedLogger;
            }

            if (resolver.TryResolve<ILoggerFactory>(out var loggerFactory))
            {
                return loggerFactory.CreateLogger<Audio<TChannels>>();
            }

            return null;
        }

        public void ApplyTo(UnityAudioBuilder<TChannels> builder)
        {
            if (_listenerPositionSource is not null)
            {
                builder.WithListenerPositionSource(_listenerPositionSource);
            }

            if (_mixerGroups is not null)
            {
                for (var i = 0; i < _mixerGroups.Count; i++)
                {
                    var (selector, group) = _mixerGroups[i];
                    builder.WithMixerGroup(selector, group);
                }
            }

            if (_configurers is not null)
            {
                for (var i = 0; i < _configurers.Count; i++)
                {
                    builder.Configure(_configurers[i]);
                }
            }
        }

        public void Clear()
        {
            _resourceLoaderFactory = null;
            _listenerPositionSource = null;
            _mixerGroups?.Clear();
            _mixerGroups = null;
            _configurers?.Clear();
            _configurers = null;
            _explicitLogger = null;
        }
    }
}
