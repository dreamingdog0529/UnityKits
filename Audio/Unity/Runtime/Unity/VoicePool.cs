using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.Audio;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class VoicePool : IDisposable
    {
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const int NoVoiceIndex = -1;

        private readonly UnityAudioBackend _backend;
        private readonly Func<AudioChannel, AudioMixerGroup?> _mixerGroupResolver;
        private readonly ILogger _logger;
        private readonly AudioSource[] _sources;
        private readonly PooledVoice[] _voices;
        private readonly Dictionary<AudioChannel, int> _activeCountByChannel = new();
        private long _nextPlayOrder;

        public VoicePool(
            UnityAudioBackend backend,
            GameObject host,
            int pooledSourceCount,
            Func<AudioChannel, AudioMixerGroup?> mixerGroupResolver,
            ILogger logger
        )
        {
            _backend = backend;
            _mixerGroupResolver = mixerGroupResolver;
            _logger = logger;
            _sources = new AudioSource[pooledSourceCount];
            _voices = new PooledVoice[pooledSourceCount];

            for (var i = 0; i < pooledSourceCount; i++)
            {
                var source = host.AddComponent<AudioSource>();
                source.playOnAwake = false;
                _sources[i] = source;
                _voices[i].Source = source;
            }
        }

        public IReadOnlyList<AudioSource> Sources => _sources;

        public bool NeedsUpdate
        {
            get
            {
                for (var i = 0; i < _voices.Length; i++)
                {
                    ref var voice = ref _voices[i];
                    if (voice.IsActive && !voice.IsPaused && (voice.IsFadingIn || !voice.IsLooping))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool HasActiveVoices(AudioChannel channel) =>
            _activeCountByChannel.TryGetValue(channel, out var count) && count > 0;

        public void Play(AudioDefinition definition, AudioClipLease lease)
        {
            var voiceIndex = AcquireVoiceIndex(definition);
            ref var voice = ref _voices[voiceIndex];

            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var isFadingIn = fadeInSeconds > ZeroDurationSeconds;
            var isPaused = definition.Channel.IsEffectivelyPaused;

            voice.Channel = definition.Channel;
            voice.Definition = definition;
            voice.Lease = lease;
            voice.PlayOrder = ++_nextPlayOrder;
            voice.IsActive = true;
            voice.IsLooping = definition.Loop;
            voice.IsPaused = isPaused;
            voice.IsFadingIn = isFadingIn;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = fadeInSeconds;
            voice.FadeFactor = isFadingIn ? ZeroFadeFactor : FullFadeFactor;

            IncrementChannelCount(definition.Channel);

            if (voice.Source != null)
            {
                voice.Source.clip = lease.Clip;
                voice.Source.loop = definition.Loop;
                voice.Source.outputAudioMixerGroup = _mixerGroupResolver(definition.Channel);
                voice.Source.volume = definition.Channel.EffectiveVolume * definition.Volume * voice.FadeFactor;
                voice.Source.pitch = definition.Channel.EffectivePitch * definition.Pitch;
                voice.Source.Play();

                if (isPaused)
                {
                    voice.Source.Pause();
                }
            }
        }

        public void Tick(float deltaTime)
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive || voice.IsPaused)
                {
                    continue;
                }

                if (!voice.IsLooping && (voice.Source == null || !voice.Source.isPlaying))
                {
                    var finishedChannel = voice.Channel;
                    ClearVoice(ref voice);
                    if (finishedChannel is not null && DecrementChannelCount(finishedChannel) == 0)
                    {
                        _backend.OnChannelVoicePoolIdle(finishedChannel);
                    }

                    continue;
                }

                if (voice.IsFadingIn)
                {
                    voice.FadeElapsedSeconds += deltaTime;
                    if (voice.FadeElapsedSeconds >= voice.FadeInSeconds)
                    {
                        voice.FadeFactor = FullFadeFactor;
                        voice.IsFadingIn = false;
                    }
                    else
                    {
                        voice.FadeFactor = Mathf.Clamp01(voice.FadeElapsedSeconds / voice.FadeInSeconds);
                    }

                    if (voice.Source != null && voice.Channel is not null && voice.Definition is not null)
                    {
                        voice.Source.volume =
                            voice.Channel.EffectiveVolume * voice.Definition.Volume * voice.FadeFactor;
                    }
                }
            }
        }

        public void ApplyState(AudioChannel channel)
        {
            if (!HasActiveVoices(channel))
            {
                return;
            }

            var effectiveVolume = channel.EffectiveVolume;
            var effectivePitch = channel.EffectivePitch;
            var shouldPause = channel.IsEffectivelyPaused;

            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (
                    voice.IsActive
                    && ReferenceEquals(voice.Channel, channel)
                    && voice.Source != null
                    && voice.Definition is not null
                )
                {
                    voice.Source.volume = effectiveVolume * voice.Definition.Volume * voice.FadeFactor;
                    voice.Source.pitch = effectivePitch * voice.Definition.Pitch;

                    if (voice.IsPaused != shouldPause)
                    {
                        voice.IsPaused = shouldPause;
                        if (shouldPause)
                        {
                            voice.Source.Pause();
                        }
                        else
                        {
                            voice.Source.UnPause();
                        }
                    }
                }
            }
        }

        public void RefreshMixerGroup(AudioChannel channel)
        {
            if (!HasActiveVoices(channel))
            {
                return;
            }

            var group = _mixerGroupResolver(channel);
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.IsActive && ReferenceEquals(voice.Channel, channel) && voice.Source != null)
                {
                    voice.Source.outputAudioMixerGroup = group;
                }
            }
        }

        public void StopChannel(AudioChannel channel)
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.IsActive && ReferenceEquals(voice.Channel, channel))
                {
                    ClearVoice(ref voice);
                }
            }

            _activeCountByChannel[channel] = 0;
        }

        public void StopAll()
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.IsActive || voice.Lease.HasValue || (voice.Source != null && voice.Source.clip != null))
                {
                    ClearVoice(ref voice);
                }
            }

            _activeCountByChannel.Clear();
        }

        public void Dispose() => StopAll();

        private int AcquireVoiceIndex(AudioDefinition incomingDefinition)
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive)
                {
                    return i;
                }

                if (!voice.IsPaused && (voice.Source == null || !voice.Source.isPlaying))
                {
                    var finishedChannel = voice.Channel;
                    ClearVoice(ref voice);
                    if (
                        finishedChannel is not null
                        && DecrementChannelCount(finishedChannel) == 0
                        && !ReferenceEquals(finishedChannel, incomingDefinition.Channel)
                    )
                    {
                        _backend.OnChannelVoicePoolIdle(finishedChannel);
                    }

                    return i;
                }
            }

            var oldestNonLoopingIndex = NoVoiceIndex;
            var oldestNonLoopingOrder = long.MaxValue;
            var oldestOverallIndex = 0;
            var oldestOverallOrder = long.MaxValue;

            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.PlayOrder < oldestOverallOrder)
                {
                    oldestOverallOrder = voice.PlayOrder;
                    oldestOverallIndex = i;
                }

                if (!voice.IsLooping && voice.PlayOrder < oldestNonLoopingOrder)
                {
                    oldestNonLoopingOrder = voice.PlayOrder;
                    oldestNonLoopingIndex = i;
                }
            }

            var stealIndex = oldestNonLoopingIndex != NoVoiceIndex ? oldestNonLoopingIndex : oldestOverallIndex;
            ref var stolenVoice = ref _voices[stealIndex];
            var stolenChannel = stolenVoice.Channel;
            var stolenChannelPath = stolenChannel?.Path ?? string.Empty;

            _logger.LogWarning(
                "Voice pool exhausted ({PooledSourceCount} voices). Stealing voice from channel '{StolenChannelPath}' for '{Address}'.",
                _voices.Length,
                stolenChannelPath,
                incomingDefinition.Address
            );

            ClearVoice(ref stolenVoice);
            if (
                stolenChannel is not null
                && DecrementChannelCount(stolenChannel) == 0
                && !ReferenceEquals(stolenChannel, incomingDefinition.Channel)
            )
            {
                _backend.OnChannelVoicePoolIdle(stolenChannel);
            }

            return stealIndex;
        }

        private void IncrementChannelCount(AudioChannel channel)
        {
            _activeCountByChannel.TryGetValue(channel, out var count);
            _activeCountByChannel[channel] = count + 1;
        }

        private int DecrementChannelCount(AudioChannel channel)
        {
            if (!_activeCountByChannel.TryGetValue(channel, out var count) || count <= 1)
            {
                _activeCountByChannel[channel] = 0;
                return 0;
            }

            var next = count - 1;
            _activeCountByChannel[channel] = next;
            return next;
        }

        private void ClearVoice(ref PooledVoice voice)
        {
            if (voice.Source != null)
            {
                voice.Source.Stop();
                voice.Source.clip = null;
            }

            var lease = voice.Lease;
            var address = voice.Definition?.Address ?? string.Empty;
            voice.Lease = null;
            voice.Channel = null;
            voice.Definition = null;
            voice.IsActive = false;
            voice.IsLooping = false;
            voice.IsPaused = false;
            voice.IsFadingIn = false;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = ZeroDurationSeconds;
            voice.FadeFactor = FullFadeFactor;

            if (lease.HasValue)
            {
                UnityAudioBackend.DisposeLeaseSafely(lease.Value, address, _logger);
            }
        }

        private struct PooledVoice
        {
            public AudioSource Source;
            public AudioChannel? Channel;
            public AudioDefinition? Definition;
            public AudioClipLease? Lease;
            public long PlayOrder;
            public bool IsActive;
            public bool IsLooping;
            public bool IsPaused;
            public bool IsFadingIn;
            public float FadeElapsedSeconds;
            public float FadeInSeconds;
            public float FadeFactor;
        }
    }
}
