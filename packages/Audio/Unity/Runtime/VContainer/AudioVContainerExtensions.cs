using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine.Audio;
using VContainer;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    public static class AudioVContainerExtensions
    {
        public static AudioRegistrationBuilder<TChannels> RegisterAudio<TChannels>(
            this IContainerBuilder builder,
            Func<IObjectResolver, IAudioClipLoader>? clipLoaderFactory = null
        )
            where TChannels : AudioChannel, IAudioChannelSet, new()
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new AudioRegistrationOptions<TChannels>(clipLoaderFactory);

            builder
                .Register(
                    resolver =>
                    {
                        try
                        {
                            var clipLoader = options.ResolveClipLoader(resolver);
                            var logger = options.ResolveLogger(resolver);
                            var audioBuilder = UnityAudio
                                .Create<TChannels>(clipLoader)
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

        public AudioRegistrationBuilder<TChannels> WithClipLoader(IAudioClipLoader clipLoader)
        {
            if (clipLoader is null)
            {
                throw new ArgumentNullException(nameof(clipLoader));
            }

            _options.SetClipLoaderFactory(_ => clipLoader);
            return this;
        }

        public AudioRegistrationBuilder<TChannels> WithClipLoader(Func<IObjectResolver, IAudioClipLoader> factory)
        {
            if (factory is null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            _options.SetClipLoaderFactory(factory);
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
        private Func<IObjectResolver, IAudioClipLoader>? _clipLoaderFactory;
        private List<(Func<TChannels, AudioChannel> Selector, AudioMixerGroup? Group)>? _mixerGroups;
        private List<Action<Audio<TChannels>>>? _configurers;
        private ILogger? _explicitLogger;
        private bool _hasExplicitLogger;

        public AudioRegistrationOptions(Func<IObjectResolver, IAudioClipLoader>? clipLoaderFactory)
        {
            _clipLoaderFactory = clipLoaderFactory;
        }

        public AudioOptions AudioOptions { get; } = new();

        public void SetClipLoaderFactory(Func<IObjectResolver, IAudioClipLoader> factory)
        {
            _clipLoaderFactory = factory;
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

        public IAudioClipLoader ResolveClipLoader(IObjectResolver resolver)
        {
            if (_clipLoaderFactory is not null)
            {
                return _clipLoaderFactory(resolver);
            }

            return resolver.Resolve<IAudioClipLoader>();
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
            _clipLoaderFactory = null;
            _mixerGroups?.Clear();
            _mixerGroups = null;
            _configurers?.Clear();
            _configurers = null;
            _explicitLogger = null;
        }
    }
}
