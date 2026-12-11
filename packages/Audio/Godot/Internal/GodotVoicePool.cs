using System;
using System.Collections.Generic;
using Godot;
using Microsoft.Extensions.Logging;

namespace UnityKits.Audio.Godot.Internal
{
    internal sealed class GodotVoicePool : IDisposable
    {
        private const string Voice2DNodeNamePrefix = "Voice2D_";
        private const string Voice3DNodeNamePrefix = "Voice3D_";
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const float ZeroDistanceSquared = 0f;
        private const int NoVoiceIndex = -1;
        private const long InvalidGeneration = 0;

        private readonly GodotAudioBackend _backend;
        private readonly Func<AudioChannel, StringName> _busResolver;
        private readonly ILogger _logger;
        private readonly PooledVoice[] _voices;
        private readonly Dictionary<AudioChannel, int> _activeCountByChannel = new();
        private long _nextPlayOrder;

        public GodotVoicePool(
            GodotAudioBackend backend,
            Node host,
            int pooledSourceCount,
            Func<AudioChannel, StringName> busResolver,
            ILogger logger
        )
        {
            _backend = backend;
            _busResolver = busResolver;
            _logger = logger;
            _voices = new PooledVoice[pooledSourceCount];

            for (var i = 0; i < pooledSourceCount; i++)
            {
                var player2D = new AudioStreamPlayer { Name = $"{Voice2DNodeNamePrefix}{i}", Autoplay = false };
                var player3D = new AudioStreamPlayer3D { Name = $"{Voice3DNodeNamePrefix}{i}", Autoplay = false };
                host.AddChild(player2D);
                host.AddChild(player3D);
                _voices[i].Player2D = player2D;
                _voices[i].Player3D = player3D;
            }
        }

        public bool NeedsUpdate
        {
            get
            {
                for (var i = 0; i < _voices.Length; i++)
                {
                    ref var voice = ref _voices[i];
                    if (voice.IsActive && !voice.IsPaused)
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
            GodotAudioStreamLease lease,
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
                bool hasSourcePosition;
                AudioPosition sourcePosition;
                try
                {
                    hasSourcePosition = positionSource.TryGetPosition(out sourcePosition);
                }
                catch (Exception exception)
                {
                    if (_logger.IsEnabled(LogLevel.Warning))
                    {
                        GodotAudioLog.PositionSourceFailed(_logger, definition.Address, exception);
                    }

                    hasSourcePosition = false;
                    sourcePosition = AudioPosition.Zero;
                }

                if (hasSourcePosition)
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
            var isThreeDimensional = spatial.IsThreeDimensional;

            voice.Channel = definition.Channel;
            voice.Definition = definition;
            voice.Lease = lease;
            voice.Generation++;
            voice.PlayOrder = ++_nextPlayOrder;
            voice.Priority = definition.Priority;
            voice.PositionSource = positionSource;
            voice.IsThreeDimensional = isThreeDimensional;
            voice.HasSpatialPosition = isThreeDimensional && hasPosition;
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

            var bus = _busResolver(definition.Channel);
            var volumeDb = GodotAudioPlayerUtility.LinearToVolumeDb(
                definition.Channel.EffectiveVolume * definition.Volume * voice.FadeFactor
            );
            var pitchScale = GodotAudioPlayerUtility.ClampPitchScale(
                definition.Channel.EffectivePitch * definition.Pitch
            );

            if (isThreeDimensional)
            {
                GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player2D);
                var player3D = voice.Player3D;
                if (player3D is not null && GodotObject.IsInstanceValid(player3D))
                {
                    SetPlayer3DPosition(player3D, hasPosition ? resolvedPosition.ToGodotVector3() : Vector3.Zero);
                    GodotAudioPlayerUtility.ApplySpatialSettings(player3D, in spatial, _logger, definition.Address);
                    player3D.Bus = bus;
                    player3D.VolumeDb = volumeDb;
                    player3D.PitchScale = pitchScale;
                    player3D.Stream = lease.Stream;
                    player3D.StreamPaused = false;
                    player3D.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);

                    if (isPaused)
                    {
                        player3D.StreamPaused = true;
                    }
                }
            }
            else
            {
                GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player3D);
                var player2D = voice.Player2D;
                if (player2D is not null && GodotObject.IsInstanceValid(player2D))
                {
                    player2D.Bus = bus;
                    player2D.VolumeDb = volumeDb;
                    player2D.PitchScale = pitchScale;
                    player2D.Stream = lease.Stream;
                    player2D.StreamPaused = false;
                    player2D.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);

                    if (isPaused)
                    {
                        player2D.StreamPaused = true;
                    }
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

                if (voice.PositionSource is not null)
                {
                    UpdateVoicePositionSource(ref voice);
                }

                var isPlaying = IsVoicePlayerPlaying(in voice);
                if (!isPlaying)
                {
                    if (voice.IsLooping && TryRestartLoopingVoice(in voice))
                    {
                        ApplyVoiceVolume(in voice);
                    }
                    else
                    {
                        var finishedChannel = voice.Channel;
                        ClearVoice(ref voice);
                        if (finishedChannel is not null && DecrementChannelCount(finishedChannel) == 0)
                        {
                            _backend.OnChannelVoicePoolIdle(finishedChannel, notifyStopped: false);
                        }

                        continue;
                    }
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
                        voice.FadeFactor = Math.Clamp(
                            voice.FadeElapsedSeconds / voice.FadeInSeconds,
                            ZeroFadeFactor,
                            FullFadeFactor
                        );
                    }

                    ApplyVoiceVolume(in voice);
                }
            }
        }

        public bool IsAlive(int voiceIndex, long generation)
        {
            if ((uint)voiceIndex >= (uint)_voices.Length || generation <= InvalidGeneration)
            {
                return false;
            }

            ref var voice = ref _voices[voiceIndex];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return false;
            }

            if (voice.IsPaused || voice.IsLooping)
            {
                return true;
            }

            return IsVoicePlayerPlaying(in voice);
        }

        public bool Stop(int voiceIndex, long generation, out AudioChannel? stoppedChannel, out bool channelBecameIdle)
        {
            stoppedChannel = null;
            channelBecameIdle = false;

            if ((uint)voiceIndex >= (uint)_voices.Length || generation <= InvalidGeneration)
            {
                return false;
            }

            ref var voice = ref _voices[voiceIndex];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return false;
            }

            stoppedChannel = voice.Channel;
            ClearVoice(ref voice);
            if (stoppedChannel is not null)
            {
                channelBecameIdle = DecrementChannelCount(stoppedChannel) == 0;
            }

            return true;
        }

        public bool SetPosition(int voiceIndex, long generation, AudioPosition position)
        {
            if ((uint)voiceIndex >= (uint)_voices.Length || generation <= InvalidGeneration)
            {
                return false;
            }

            ref var voice = ref _voices[voiceIndex];
            if (!voice.IsActive || voice.Generation != generation)
            {
                return false;
            }

            voice.PositionSource = null;
            voice.LastPosition = position;
            voice.HasSpatialPosition = voice.IsThreeDimensional;

            if (voice.IsThreeDimensional && voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
            {
                SetPlayer3DPosition(voice.Player3D, position.ToGodotVector3());
            }

            return true;
        }

        public void ApplyState(AudioChannel channel)
        {
            var shouldPause = channel.IsEffectivelyPaused;
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive || !ReferenceEquals(voice.Channel, channel))
                {
                    continue;
                }

                ApplyVoiceVolume(in voice);
                ApplyVoicePitch(in voice);

                if (shouldPause != voice.IsPaused)
                {
                    voice.IsPaused = shouldPause;
                    SetVoicePaused(in voice, shouldPause);
                }
            }
        }

        public void RefreshBus(AudioChannel channel)
        {
            var bus = _busResolver(channel);
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive || !ReferenceEquals(voice.Channel, channel))
                {
                    continue;
                }

                if (voice.IsThreeDimensional)
                {
                    if (voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
                    {
                        voice.Player3D.Bus = bus;
                    }
                }
                else if (voice.Player2D is not null && GodotObject.IsInstanceValid(voice.Player2D))
                {
                    voice.Player2D.Bus = bus;
                }
            }
        }

        public void StopChannel(AudioChannel channel)
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsActive || !ReferenceEquals(voice.Channel, channel))
                {
                    continue;
                }

                ClearVoice(ref voice);
            }

            _activeCountByChannel.Remove(channel);
        }

        public void StopAll()
        {
            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (voice.IsActive)
                {
                    ClearVoice(ref voice);
                }
                else
                {
                    GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player2D);
                    GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player3D);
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
                if (!_voices[i].IsActive)
                {
                    acquiredIndex = i;
                    return true;
                }
            }

            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                if (!voice.IsPaused && !voice.IsLooping && !IsVoicePlayerPlaying(in voice))
                {
                    var finishedChannel = voice.Channel;
                    ClearVoice(ref voice);
                    if (
                        finishedChannel is not null
                        && DecrementChannelCount(finishedChannel) == 0
                        && !ReferenceEquals(finishedChannel, incomingDefinition.Channel)
                    )
                    {
                        _backend.OnChannelVoicePoolIdle(finishedChannel, notifyStopped: false);
                    }

                    acquiredIndex = i;
                    return true;
                }
            }

            var listenerPosition = resolveListenerPosition();
            var candidateIndex = NoVoiceIndex;
            var candidateDistanceSq = ZeroDistanceSquared;

            for (var i = 0; i < _voices.Length; i++)
            {
                ref var voice = ref _voices[i];
                var distanceSq = ComputeDistanceSquaredFromListener(in voice, listenerPosition);
                if (
                    candidateIndex == NoVoiceIndex
                    || IsWeakerCandidate(in voice, distanceSq, in _voices[candidateIndex], candidateDistanceSq)
                )
                {
                    candidateIndex = i;
                    candidateDistanceSq = distanceSq;
                }
            }

            if (candidateIndex == NoVoiceIndex)
            {
                acquiredIndex = NoVoiceIndex;
                return false;
            }

            ref var victim = ref _voices[candidateIndex];
            if (victim.Priority > incomingDefinition.Priority)
            {
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    GodotAudioLog.VoicePoolRejected(
                        _logger,
                        incomingDefinition.Address,
                        incomingDefinition.Priority,
                        victim.Priority
                    );
                }

                acquiredIndex = NoVoiceIndex;
                return false;
            }

            if (_logger.IsEnabled(LogLevel.Warning))
            {
                GodotAudioLog.VoicePoolStolen(
                    _logger,
                    victim.Definition?.Address ?? string.Empty,
                    victim.Priority,
                    incomingDefinition.Address,
                    incomingDefinition.Priority
                );
            }

            var stolenChannel = victim.Channel;
            ClearVoice(ref victim);
            if (
                stolenChannel is not null
                && DecrementChannelCount(stolenChannel) == 0
                && !ReferenceEquals(stolenChannel, incomingDefinition.Channel)
            )
            {
                _backend.OnChannelVoicePoolIdle(stolenChannel, notifyStopped: true);
            }

            acquiredIndex = candidateIndex;
            return true;
        }

        private static bool IsWeakerCandidate(
            in PooledVoice candidate,
            float candidateDistanceSq,
            in PooledVoice currentWeakest,
            float currentWeakestDistanceSq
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

            if (candidateDistanceSq != currentWeakestDistanceSq)
            {
                return candidateDistanceSq > currentWeakestDistanceSq;
            }

            return candidate.PlayOrder < currentWeakest.PlayOrder;
        }

        private static float ComputeDistanceSquaredFromListener(in PooledVoice voice, AudioPosition? listenerPosition)
        {
            if (!listenerPosition.HasValue || !voice.HasSpatialPosition)
            {
                return ZeroDistanceSquared;
            }

            return voice.LastPosition.DistanceSquaredTo(listenerPosition.Value);
        }

        private void UpdateVoicePositionSource(ref PooledVoice voice)
        {
            var positionSource = voice.PositionSource;
            if (positionSource is null)
            {
                return;
            }

            bool hasPosition;
            AudioPosition position;
            try
            {
                hasPosition = positionSource.TryGetPosition(out position);
            }
            catch (Exception exception)
            {
                if (_logger.IsEnabled(LogLevel.Warning))
                {
                    GodotAudioLog.PositionSourceFailed(_logger, voice.Definition?.Address ?? string.Empty, exception);
                }

                voice.PositionSource = null;
                return;
            }

            if (!hasPosition)
            {
                voice.PositionSource = null;
                return;
            }

            voice.LastPosition = position;
            voice.HasSpatialPosition = voice.IsThreeDimensional;

            if (voice.IsThreeDimensional && voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
            {
                SetPlayer3DPosition(voice.Player3D, position.ToGodotVector3());
            }
        }

        private static bool IsVoicePlayerPlaying(in PooledVoice voice)
        {
            if (voice.IsThreeDimensional)
            {
                return voice.Player3D is not null
                    && GodotObject.IsInstanceValid(voice.Player3D)
                    && voice.Player3D.Playing;
            }

            return voice.Player2D is not null && GodotObject.IsInstanceValid(voice.Player2D) && voice.Player2D.Playing;
        }

        private static bool TryRestartLoopingVoice(in PooledVoice voice)
        {
            if (voice.IsThreeDimensional)
            {
                if (
                    voice.Player3D is not null
                    && GodotObject.IsInstanceValid(voice.Player3D)
                    && voice.Player3D.Stream is not null
                )
                {
                    voice.Player3D.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);
                    return true;
                }

                return false;
            }

            if (
                voice.Player2D is not null
                && GodotObject.IsInstanceValid(voice.Player2D)
                && voice.Player2D.Stream is not null
            )
            {
                voice.Player2D.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);
                return true;
            }

            return false;
        }

        private static void ApplyVoiceVolume(in PooledVoice voice)
        {
            if (voice.Channel is null || voice.Definition is null)
            {
                return;
            }

            var volumeDb = GodotAudioPlayerUtility.LinearToVolumeDb(
                voice.Channel.EffectiveVolume * voice.Definition.Volume * voice.FadeFactor
            );

            if (voice.IsThreeDimensional)
            {
                if (voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
                {
                    voice.Player3D.VolumeDb = volumeDb;
                }
            }
            else if (voice.Player2D is not null && GodotObject.IsInstanceValid(voice.Player2D))
            {
                voice.Player2D.VolumeDb = volumeDb;
            }
        }

        private static void ApplyVoicePitch(in PooledVoice voice)
        {
            if (voice.Channel is null || voice.Definition is null)
            {
                return;
            }

            var pitchScale = GodotAudioPlayerUtility.ClampPitchScale(
                voice.Channel.EffectivePitch * voice.Definition.Pitch
            );

            if (voice.IsThreeDimensional)
            {
                if (voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
                {
                    voice.Player3D.PitchScale = pitchScale;
                }
            }
            else if (voice.Player2D is not null && GodotObject.IsInstanceValid(voice.Player2D))
            {
                voice.Player2D.PitchScale = pitchScale;
            }
        }

        private static void SetVoicePaused(in PooledVoice voice, bool paused)
        {
            if (voice.IsThreeDimensional)
            {
                if (voice.Player3D is not null && GodotObject.IsInstanceValid(voice.Player3D))
                {
                    voice.Player3D.StreamPaused = paused;
                }
            }
            else if (voice.Player2D is not null && GodotObject.IsInstanceValid(voice.Player2D))
            {
                voice.Player2D.StreamPaused = paused;
            }
        }

        private static void SetPlayer3DPosition(AudioStreamPlayer3D player3D, Vector3 position)
        {
            if (player3D.IsInsideTree())
            {
                player3D.GlobalPosition = position;
            }
            else
            {
                player3D.Position = position;
            }
        }

        private void ClearVoice(ref PooledVoice voice)
        {
            GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player2D);
            GodotAudioPlayerUtility.StopAndClearPlayer(voice.Player3D);

            var lease = voice.Lease;
            var address = voice.Definition?.Address ?? string.Empty;

            voice.Channel = null;
            voice.Definition = null;
            voice.Lease = null;
            voice.PositionSource = null;
            voice.IsThreeDimensional = false;
            voice.HasSpatialPosition = false;
            voice.LastPosition = AudioPosition.Zero;
            voice.Priority = AudioDefinition.DefaultPriority;
            voice.IsActive = false;
            voice.IsLooping = false;
            voice.IsPaused = false;
            voice.IsFadingIn = false;
            voice.FadeElapsedSeconds = ZeroDurationSeconds;
            voice.FadeInSeconds = ZeroDurationSeconds;
            voice.FadeFactor = FullFadeFactor;

            GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, address);
        }

        private void IncrementChannelCount(AudioChannel channel)
        {
            if (_activeCountByChannel.TryGetValue(channel, out var count))
            {
                _activeCountByChannel[channel] = count + 1;
            }
            else
            {
                _activeCountByChannel[channel] = 1;
            }
        }

        private int DecrementChannelCount(AudioChannel channel)
        {
            if (!_activeCountByChannel.TryGetValue(channel, out var count))
            {
                return 0;
            }

            var next = count - 1;
            if (next <= 0)
            {
                _activeCountByChannel.Remove(channel);
                return 0;
            }

            _activeCountByChannel[channel] = next;
            return next;
        }

        private struct PooledVoice
        {
            public AudioStreamPlayer? Player2D;
            public AudioStreamPlayer3D? Player3D;
            public AudioChannel? Channel;
            public AudioDefinition? Definition;
            public GodotAudioStreamLease? Lease;
            public IAudioPositionSource? PositionSource;
            public long Generation;
            public long PlayOrder;
            public int Priority;
            public AudioPosition LastPosition;
            public bool IsThreeDimensional;
            public bool HasSpatialPosition;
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
