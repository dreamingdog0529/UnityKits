using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class VoicePool : IDisposable
    {
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const int NoVoiceIndex = -1;

        private readonly AudioEngine _engine;
        private readonly ILogger _logger;
        private readonly AudioSource[] _sources;
        private readonly PooledVoice[] _voices;
        private readonly Dictionary<AudioChannel, int> _activeCountByChannel = new();
        private long _nextPlayOrder;

        public VoicePool(AudioEngine engine, GameObject host, int pooledSourceCount, ILogger logger)
        {
            _engine = engine;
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
                    if (voice.IsActive && (voice.IsFadingIn || !voice.IsLooping))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool HasActiveVoices(AudioChannel channel) => _activeCountByChannel.TryGetValue(channel, out var count) && count > 0;

        public void Play(AudioDefinition definition, AudioClip clip)
        {
            var voiceIndex = AcquireVoiceIndex(definition);
            ref var voice = ref _voices[voiceIndex];

            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var isFadingIn = fadeInSeconds > ZeroDurationSeconds;

            voice.Channel = definition.Channel;
            voice.Definition = definition;
            voice.PlayOrder = ++_nextPlayOrder;
            voice.IsActive = true;
            voice.IsLooping = definition.Loop;
            voice.IsFadingIn = isFadingIn;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = fadeInSeconds;
            voice.FadeFactor = isFadingIn ? ZeroFadeFactor : FullFadeFactor;

            IncrementChannelCount(definition.Channel);

            if (voice.Source != null)
            {
                voice.Source.clip = clip;
                voice.Source.loop = definition.Loop;
                voice.Source.volume = definition.Channel.EffectiveVolumeValue * definition.Volume * voice.FadeFactor;
                voice.Source.Play();
            }
        }

        public void Tick(float deltaTime)
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive)
                {
                    continue;
                }

                if (!voice.IsLooping && (voice.Source == null || !voice.Source.isPlaying))
                {
                    var finishedChannel = voice.Channel;
                    ClearVoice(ref voice);
                    if (finishedChannel is not null && DecrementChannelCount(finishedChannel) == 0)
                    {
                        _engine.OnChannelVoicePoolIdle(finishedChannel);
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
                        voice.Source.volume = voice.Channel.EffectiveVolumeValue * voice.Definition.Volume * voice.FadeFactor;
                    }
                }
            }
        }

        public void ApplyVolume(AudioChannel channel)
        {
            var effectiveVolume = channel.EffectiveVolumeValue;
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.IsActive && ReferenceEquals(voice.Channel, channel) && voice.Source != null && voice.Definition is not null)
                {
                    voice.Source.volume = effectiveVolume * voice.Definition.Volume * voice.FadeFactor;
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
                if (voice.IsActive || (voice.Source != null && voice.Source.clip != null))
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

                if (voice.Source == null || !voice.Source.isPlaying)
                {
                    var finishedChannel = voice.Channel;
                    ClearVoice(ref voice);
                    if (finishedChannel is not null && DecrementChannelCount(finishedChannel) == 0 && !ReferenceEquals(finishedChannel, incomingDefinition.Channel))
                    {
                        _engine.OnChannelVoicePoolIdle(finishedChannel);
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

            _logger.LogWarning("Voice pool exhausted ({PooledSourceCount} voices). Stealing voice from channel '{StolenChannelPath}' for '{Address}'.", _voices.Length, stolenChannelPath, incomingDefinition.Address);

            ClearVoice(ref stolenVoice);
            if (stolenChannel is not null && DecrementChannelCount(stolenChannel) == 0 && !ReferenceEquals(stolenChannel, incomingDefinition.Channel))
            {
                _engine.OnChannelVoicePoolIdle(stolenChannel);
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

        private static void ClearVoice(ref PooledVoice voice)
        {
            if (voice.Source != null)
            {
                voice.Source.Stop();
                voice.Source.clip = null;
            }

            voice.Channel = null;
            voice.Definition = null;
            voice.IsActive = false;
            voice.IsLooping = false;
            voice.IsFadingIn = false;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = ZeroDurationSeconds;
            voice.FadeFactor = FullFadeFactor;
        }

        private struct PooledVoice
        {
            public AudioSource Source;
            public AudioChannel? Channel;
            public AudioDefinition? Definition;
            public long PlayOrder;
            public bool IsActive;
            public bool IsLooping;
            public bool IsFadingIn;
            public float FadeElapsedSeconds;
            public float FadeInSeconds;
            public float FadeFactor;
        }
    }
}
