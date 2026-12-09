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
        private const string VoiceObjectNamePrefix = "Voice_";
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const float ZeroDistanceSquared = 0f;
        private const float DefaultPanStereo = 0f;
        private const int DefaultUnityAudioSourcePriority = 128;
        private const int NoVoiceIndex = -1;
        private const long InvalidGeneration = 0;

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
                var voiceObject = new GameObject($"{VoiceObjectNamePrefix}{i}");
                voiceObject.transform.SetParent(host.transform, false);
                var source = voiceObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                _sources[i] = source;
                _voices[i].Transform = voiceObject.transform;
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
                    if (
                        voice.IsActive
                        && !voice.IsPaused
                        && (voice.PositionSource is not null || voice.IsFadingIn || !voice.IsLooping)
                    )
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public bool HasActiveVoices(AudioChannel channel) =>
            _activeCountByChannel.TryGetValue(channel, out var count) && count > 0;

        public bool TryPlay(
            AudioDefinition definition,
            AudioResourceLease lease,
            Func<AudioPosition?> resolveListenerPosition,
            out int voiceIndex,
            out long generation
        )
        {
            var positionSource = definition.PositionSource;
            var resolvedPosition = AudioPosition.Zero;
            var hasPosition = false;

            if (positionSource is not null)
            {
                if (positionSource.TryGetPosition(out var sourcePosition))
                {
                    resolvedPosition = sourcePosition;
                    hasPosition = true;
                }
                else
                {
                    positionSource = null;
                    if (definition.Position.HasValue)
                    {
                        resolvedPosition = definition.Position.Value;
                        hasPosition = true;
                    }
                }
            }
            else if (definition.Position.HasValue)
            {
                resolvedPosition = definition.Position.Value;
                hasPosition = true;
            }

            if (!TryAcquireVoiceIndex(definition, resolveListenerPosition, out voiceIndex))
            {
                generation = InvalidGeneration;
                return false;
            }

            ref var voice = ref _voices[voiceIndex];

            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var isFadingIn = fadeInSeconds > ZeroDurationSeconds;
            var isPaused = definition.Channel.IsEffectivelyPaused;
            var spatial = definition.SpatialSettings;

            voice.Channel = definition.Channel;
            voice.Definition = definition;
            voice.Lease = lease;
            voice.Generation++;
            voice.PlayOrder = ++_nextPlayOrder;
            voice.Priority = definition.Priority;
            voice.PositionSource = positionSource;
            voice.HasSpatialPosition = spatial.IsThreeDimensional && hasPosition;
            voice.LastPosition = resolvedPosition;
            voice.IsActive = true;
            voice.IsLooping = definition.Loop;
            voice.IsPaused = isPaused;
            voice.IsFadingIn = isFadingIn;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = fadeInSeconds;
            voice.FadeFactor = isFadingIn ? ZeroFadeFactor : FullFadeFactor;

            generation = voice.Generation;
            IncrementChannelCount(definition.Channel);

            if (voice.Transform != null)
            {
                voice.Transform.position = hasPosition ? resolvedPosition.ToUnityVector3() : Vector3.zero;
            }

            var source = voice.Source;
            if (source != null)
            {
                source.spatialBlend = spatial.SpatialBlend;
                source.minDistance = spatial.MinDistance;
                source.maxDistance = spatial.MaxDistance;
                source.rolloffMode = ToUnityRolloffMode(spatial.RolloffMode);
                source.dopplerLevel = spatial.DopplerLevel;
                source.spread = spatial.Spread;
                source.panStereo = DefaultPanStereo;
                source.priority = DefaultUnityAudioSourcePriority;
                source.loop = definition.Loop;
                source.outputAudioMixerGroup = _mixerGroupResolver(definition.Channel);
                source.volume = definition.Channel.EffectiveVolume * definition.Volume * voice.FadeFactor;
                source.pitch = definition.Channel.EffectivePitch * definition.Pitch;
                source.resource = lease.Resource;
                source.Play();

                if (isPaused)
                {
                    source.Pause();
                }
            }

            return true;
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

        public bool LateTick()
        {
            var detachedAnyPositionSource = false;

            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive || voice.IsPaused || voice.PositionSource is null)
                {
                    continue;
                }

                bool hasPosition;
                AudioPosition position;
                try
                {
                    hasPosition = voice.PositionSource.TryGetPosition(out position);
                }
                catch (Exception exception)
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        var address = voice.Definition?.Address ?? string.Empty;
                        _logger.LogWarning(
                            exception,
                            "Audio position source threw while updating voice for '{Address}'. Detaching position source.",
                            address
                        );
                    }

                    voice.PositionSource = null;
                    detachedAnyPositionSource = true;
                    continue;
                }

                if (hasPosition)
                {
                    voice.LastPosition = position;
                    if (voice.Definition is { SpatialSettings: { IsThreeDimensional: true } })
                    {
                        voice.HasSpatialPosition = true;
                    }

                    if (voice.Transform != null)
                    {
                        voice.Transform.position = position.ToUnityVector3();
                    }
                }
                else
                {
                    // Follow target was destroyed; keep playing at its last known position until natural completion.
                    voice.PositionSource = null;
                    detachedAnyPositionSource = true;
                }
            }

            return detachedAnyPositionSource;
        }

        public bool IsAlive(int index, long generation)
        {
            if (index < 0 || index >= _voices.Length || generation <= InvalidGeneration)
            {
                return false;
            }

            ref var voice = ref _voices[index];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return false;
            }

            if (voice.IsPaused)
            {
                return true;
            }

            return voice.Source != null && (voice.IsLooping || voice.Source.isPlaying);
        }

        public bool Stop(int index, long generation)
        {
            if (index < 0 || index >= _voices.Length || generation <= InvalidGeneration)
            {
                return false;
            }

            ref var voice = ref _voices[index];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return false;
            }

            var channel = voice.Channel;
            ClearVoice(ref voice);
            if (channel is not null && DecrementChannelCount(channel) == 0)
            {
                _backend.OnChannelVoicePoolIdle(channel, notifyStopped: true);
            }

            return true;
        }

        public void SetPosition(int index, long generation, AudioPosition position)
        {
            if (index < 0 || index >= _voices.Length || generation <= InvalidGeneration)
            {
                return;
            }

            ref var voice = ref _voices[index];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return;
            }

            voice.PositionSource = null;
            voice.LastPosition = position;
            if (voice.Definition is { SpatialSettings: { IsThreeDimensional: true } })
            {
                voice.HasSpatialPosition = true;
            }

            if (voice.Transform != null)
            {
                voice.Transform.position = position.ToUnityVector3();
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
                if (voice.IsActive || voice.Lease.HasValue || (voice.Source != null && voice.Source.resource != null))
                {
                    ClearVoice(ref voice);
                }
            }

            _activeCountByChannel.Clear();
        }

        public void Dispose() => StopAll();

        private bool TryAcquireVoiceIndex(
            AudioDefinition incomingDefinition,
            Func<AudioPosition?> resolveListenerPosition,
            out int acquiredIndex
        )
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive)
                {
                    acquiredIndex = i;
                    return true;
                }

                if (!voice.IsPaused && (voice.Source == null || (!voice.IsLooping && !voice.Source.isPlaying)))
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

                    acquiredIndex = i;
                    return true;
                }
            }

            var listenerPosition = resolveListenerPosition();
            var stealIndex = NoVoiceIndex;

            for (var i = 0; i < _voices.Length; i++)
            {
                ref readonly var candidate = ref _voices[i];
                if (
                    stealIndex == NoVoiceIndex
                    || IsWeakerCandidate(in candidate, in _voices[stealIndex], listenerPosition)
                )
                {
                    stealIndex = i;
                }
            }

            ref var stolenVoice = ref _voices[stealIndex];

            if (stolenVoice.Priority > incomingDefinition.Priority)
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug(
                        "Voice pool exhausted ({PooledSourceCount} voices). Rejected '{Address}' (priority: {IncomingPriority}) because weakest candidate has higher priority ({WeakestPriority}).",
                        _voices.Length,
                        incomingDefinition.Address,
                        incomingDefinition.Priority,
                        stolenVoice.Priority
                    );
                }

                acquiredIndex = NoVoiceIndex;
                return false;
            }

            var stolenChannel = stolenVoice.Channel;
            if (_logger.IsEnabled(LogLevel.Warning))
            {
                var stolenChannelPath = stolenChannel?.Path ?? string.Empty;
                _logger.LogWarning(
                    "Voice pool exhausted ({PooledSourceCount} voices). Stealing voice from channel '{StolenChannelPath}' for '{Address}'.",
                    _voices.Length,
                    stolenChannelPath,
                    incomingDefinition.Address
                );
            }

            ClearVoice(ref stolenVoice);
            if (
                stolenChannel is not null
                && DecrementChannelCount(stolenChannel) == 0
                && !ReferenceEquals(stolenChannel, incomingDefinition.Channel)
            )
            {
                _backend.OnChannelVoicePoolIdle(stolenChannel, notifyStopped: true);
            }

            acquiredIndex = stealIndex;
            return true;
        }

        private static bool IsWeakerCandidate(
            in PooledVoice candidate,
            in PooledVoice currentWeakest,
            AudioPosition? listenerPosition
        )
        {
            if (candidate.Priority != currentWeakest.Priority)
            {
                return candidate.Priority < currentWeakest.Priority;
            }

            if (candidate.IsLooping != currentWeakest.IsLooping)
            {
                return !candidate.IsLooping;
            }

            if (listenerPosition.HasValue)
            {
                var candidateDistSq = GetDistanceSquared(in candidate, listenerPosition.Value);
                var currentDistSq = GetDistanceSquared(in currentWeakest, listenerPosition.Value);
                if (!candidateDistSq.Equals(currentDistSq))
                {
                    return candidateDistSq > currentDistSq;
                }
            }

            return candidate.PlayOrder < currentWeakest.PlayOrder;
        }

        private static float GetDistanceSquared(in PooledVoice voice, AudioPosition listenerPosition) =>
            voice.HasSpatialPosition ? voice.LastPosition.DistanceSquaredTo(listenerPosition) : ZeroDistanceSquared;

        private static UnityEngine.AudioRolloffMode ToUnityRolloffMode(AudioRolloffMode mode) =>
            mode == AudioRolloffMode.Linear
                ? UnityEngine.AudioRolloffMode.Linear
                : UnityEngine.AudioRolloffMode.Logarithmic;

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
                voice.Source.resource = null;
            }

            var lease = voice.Lease;
            var address = voice.Definition?.Address ?? string.Empty;
            voice.Lease = null;
            voice.Channel = null;
            voice.Definition = null;
            voice.Priority = AudioDefinition.DefaultPriority;
            voice.PositionSource = null;
            voice.HasSpatialPosition = false;
            voice.LastPosition = AudioPosition.Zero;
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
            public Transform Transform;
            public AudioChannel? Channel;
            public AudioDefinition? Definition;
            public AudioResourceLease? Lease;
            public long Generation;
            public long PlayOrder;
            public int Priority;
            public IAudioPositionSource? PositionSource;
            public bool HasSpatialPosition;
            public AudioPosition LastPosition;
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
