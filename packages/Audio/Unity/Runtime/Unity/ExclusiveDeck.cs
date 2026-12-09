using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.Audio;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class ExclusiveDeck : IDisposable
    {
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const long InvalidGeneration = 0;

        private readonly AudioChannel _channel;
        private readonly int _deckIndex;
        private readonly ILogger _logger;
        private readonly AudioSource _sourceA;
        private readonly AudioSource _sourceB;
        private readonly Func<AudioChannel, AudioMixerGroup?> _mixerGroupResolver;

        private AudioSource _activeSource;
        private AudioSource _outgoingSource;
        private AudioResourceLease? _activeLease;
        private AudioResourceLease? _outgoingLease;
        private AudioDefinition? _activeDefinition;
        private AudioDefinition? _outgoingDefinition;
        private string? _currentAddress;
        private string? _outgoingAddress;
        private int _requestVersion;
        private long _generation;
        private bool _hasActivePlayback;
        private bool _isFading;
        private bool _isPaused;
        private float _fadeElapsedSeconds;
        private float _fadeInSeconds;
        private float _fadeOutSeconds;
        private float _activeFadeFactor = FullFadeFactor;
        private float _outgoingFadeFactor = ZeroFadeFactor;
        private float _outgoingStartFadeFactor = ZeroFadeFactor;

        public ExclusiveDeck(
            AudioChannel channel,
            int deckIndex,
            AudioSource sourceA,
            AudioSource sourceB,
            Func<AudioChannel, AudioMixerGroup?> mixerGroupResolver,
            ILogger logger
        )
        {
            _channel = channel;
            _deckIndex = deckIndex;
            _sourceA = sourceA;
            _sourceB = sourceB;
            _mixerGroupResolver = mixerGroupResolver;
            _sourceA.playOnAwake = false;
            _sourceB.playOnAwake = false;
            _activeSource = _sourceA;
            _outgoingSource = _sourceB;
            _logger = logger;
            _isPaused = channel.IsEffectivelyPaused;
        }

        public AudioChannel Channel => _channel;

        public int DeckIndex => _deckIndex;

        public AudioSource SourceA => _sourceA;

        public AudioSource SourceB => _sourceB;

        public bool HasActivePlayback => _hasActivePlayback;

        public bool NeedsUpdate =>
            !_isPaused && (_isFading || (_hasActivePlayback && _activeDefinition is { Loop: false }));

        public bool TryReusePlayingAddress(AudioDefinition definition, out long generation)
        {
            if (
                !_hasActivePlayback
                || !_activeLease.HasValue
                || _activeSource == null
                || (!_isPaused && !_activeSource.isPlaying)
                || !string.Equals(_currentAddress, definition.Address, StringComparison.Ordinal)
            )
            {
                generation = InvalidGeneration;
                return false;
            }

            _requestVersion++;
            _activeDefinition = definition;
            _activeSource.loop = definition.Loop;
            _activeSource.outputAudioMixerGroup = _mixerGroupResolver(_channel);

            ApplyState();
            generation = _generation;
            return true;
        }

        public int BeginRequest() => ++_requestVersion;

        public bool IsCurrentRequest(int version) => version == _requestVersion;

        public long StartPlayback(AudioDefinition definition, AudioResourceLease lease)
        {
            StopOutgoing();

            var outgoingHasResource = _hasActivePlayback && _activeSource != null && _activeSource.resource != null;
            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var fadeOutSeconds = (float)definition.FadeOut.TotalSeconds;

            if (!outgoingHasResource || fadeOutSeconds <= ZeroDurationSeconds)
            {
                StopActiveSourceAndReleaseLease();
                _activeLease = lease;
                _activeDefinition = definition;
                _currentAddress = definition.Address;
                _fadeInSeconds = fadeInSeconds;
                _fadeOutSeconds = ZeroDurationSeconds;
                _fadeElapsedSeconds = ZeroDurationSeconds;
                _isFading = fadeInSeconds > ZeroDurationSeconds;
                _activeFadeFactor = _isFading ? ZeroFadeFactor : FullFadeFactor;
                PlayOnActiveSource(definition, lease.Resource);
                _hasActivePlayback = true;
                _generation++;
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug(
                        "Started exclusive playback '{Address}' on channel '{ChannelPath}'.",
                        definition.Address,
                        _channel.Path
                    );
                }

                return _generation;
            }

            var previousAddress = _currentAddress;
            (_activeSource, _outgoingSource) = (_outgoingSource, _activeSource);
            StopSourceSafely(_activeSource);

            _outgoingLease = _activeLease;
            _outgoingDefinition = _activeDefinition;
            _outgoingAddress = previousAddress;
            _outgoingStartFadeFactor = _activeFadeFactor;
            _outgoingFadeFactor = _activeFadeFactor;

            _activeLease = lease;
            _activeDefinition = definition;
            _currentAddress = definition.Address;
            _fadeInSeconds = fadeInSeconds;
            _fadeOutSeconds = fadeOutSeconds;
            _fadeElapsedSeconds = ZeroDurationSeconds;
            _isFading = true;
            _activeFadeFactor = fadeInSeconds > ZeroDurationSeconds ? ZeroFadeFactor : FullFadeFactor;

            PlayOnActiveSource(definition, lease.Resource);
            ApplyOutgoingState();
            _hasActivePlayback = true;
            _generation++;

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "Started crossfade from '{PreviousAddress}' to '{Address}' on channel '{ChannelPath}' (fadeIn: {FadeIn}, fadeOut: {FadeOut}).",
                    previousAddress,
                    definition.Address,
                    _channel.Path,
                    definition.FadeIn,
                    definition.FadeOut
                );
            }

            return _generation;
        }

        public bool IsAlive(long generation)
        {
            if (!_hasActivePlayback || generation <= InvalidGeneration || generation != _generation)
            {
                return false;
            }

            if (_isPaused)
            {
                return true;
            }

            return _activeSource != null && (_activeDefinition is { Loop: true } || _activeSource.isPlaying);
        }

        public bool Stop(long generation)
        {
            if (!_hasActivePlayback || generation <= InvalidGeneration || generation != _generation)
            {
                return false;
            }

            Stop();
            return true;
        }

        public void SetPosition(long generation, AudioPosition position)
        {
            // Exclusive playback is strictly 2D; position updates are safely ignored.
        }

        public bool Tick(float deltaTime)
        {
            if (_isPaused)
            {
                return false;
            }

            if (_isFading)
            {
                _fadeElapsedSeconds += deltaTime;
                var totalSeconds = Mathf.Max(_fadeInSeconds, _fadeOutSeconds);

                if (_outgoingDefinition is not null)
                {
                    _outgoingFadeFactor =
                        _fadeOutSeconds <= ZeroDurationSeconds
                            ? ZeroFadeFactor
                            : _outgoingStartFadeFactor
                                * Mathf.Clamp01(FullFadeFactor - (_fadeElapsedSeconds / _fadeOutSeconds));
                    ApplyOutgoingVolume();
                }

                if (_activeDefinition is not null)
                {
                    _activeFadeFactor =
                        _fadeInSeconds <= ZeroDurationSeconds
                            ? FullFadeFactor
                            : Mathf.Clamp01(_fadeElapsedSeconds / _fadeInSeconds);
                    ApplyActiveVolume();
                }

                if (_fadeElapsedSeconds >= totalSeconds)
                {
                    _isFading = false;
                    StopOutgoing();
                    _activeFadeFactor = FullFadeFactor;
                    ApplyActiveVolume();
                }
            }

            if (
                _hasActivePlayback
                && _activeDefinition is { Loop: false }
                && (_activeSource == null || !_activeSource.isPlaying)
            )
            {
                _hasActivePlayback = false;
                _isFading = false;
                StopOutgoing();
                StopActiveSourceAndReleaseLease();
                _activeFadeFactor = FullFadeFactor;
                return true;
            }

            return false;
        }

        public void RefreshMixerGroup()
        {
            var group = _mixerGroupResolver(_channel);
            if (_activeSource != null)
            {
                _activeSource.outputAudioMixerGroup = group;
            }

            if (_outgoingSource != null)
            {
                _outgoingSource.outputAudioMixerGroup = group;
            }
        }

        public void ApplyState()
        {
            ApplyActiveState();
            if (_isFading)
            {
                ApplyOutgoingState();
            }

            var shouldPause = _channel.IsEffectivelyPaused;
            if (shouldPause != _isPaused)
            {
                _isPaused = shouldPause;
                if (_hasActivePlayback)
                {
                    if (shouldPause)
                    {
                        PauseSourceSafely(_activeSource);
                        if (_isFading)
                        {
                            PauseSourceSafely(_outgoingSource);
                        }
                    }
                    else
                    {
                        UnPauseSourceSafely(_activeSource);
                        if (_isFading)
                        {
                            UnPauseSourceSafely(_outgoingSource);
                        }
                    }
                }
            }
        }

        public void Stop()
        {
            _requestVersion++;
            _isFading = false;
            _hasActivePlayback = false;

            StopOutgoing();
            StopActiveSourceAndReleaseLease();

            StopSourceSafely(_sourceA);
            StopSourceSafely(_sourceB);
            _activeSource = _sourceA;
            _outgoingSource = _sourceB;
            _activeFadeFactor = FullFadeFactor;
            _outgoingFadeFactor = ZeroFadeFactor;
            _outgoingStartFadeFactor = ZeroFadeFactor;
        }

        public void Dispose() => Stop();

        private void PlayOnActiveSource(AudioDefinition definition, AudioResource resource)
        {
            if (_activeSource == null)
            {
                return;
            }

            _activeSource.resource = resource;
            _activeSource.loop = definition.Loop;
            _activeSource.outputAudioMixerGroup = _mixerGroupResolver(_channel);
            ApplyActiveState();
            _activeSource.Play();

            _isPaused = _channel.IsEffectivelyPaused;
            if (_isPaused)
            {
                _activeSource.Pause();
            }
        }

        private void ApplyActiveState()
        {
            if (_activeSource != null && _activeDefinition is not null)
            {
                _activeSource.volume = _channel.EffectiveVolume * _activeDefinition.Volume * _activeFadeFactor;
                _activeSource.pitch = _channel.EffectivePitch * _activeDefinition.Pitch;
            }
        }

        private void ApplyActiveVolume()
        {
            if (_activeSource != null && _activeDefinition is not null)
            {
                _activeSource.volume = _channel.EffectiveVolume * _activeDefinition.Volume * _activeFadeFactor;
            }
        }

        private void ApplyOutgoingState()
        {
            if (_outgoingSource != null && _outgoingDefinition is not null)
            {
                _outgoingSource.volume = _channel.EffectiveVolume * _outgoingDefinition.Volume * _outgoingFadeFactor;
                _outgoingSource.pitch = _channel.EffectivePitch * _outgoingDefinition.Pitch;
            }
        }

        private void ApplyOutgoingVolume()
        {
            if (_outgoingSource != null && _outgoingDefinition is not null)
            {
                _outgoingSource.volume = _channel.EffectiveVolume * _outgoingDefinition.Volume * _outgoingFadeFactor;
            }
        }

        private void StopActiveSourceAndReleaseLease()
        {
            StopSourceSafely(_activeSource);
            var lease = _activeLease;
            var address = _currentAddress;
            _activeLease = null;
            _activeDefinition = null;
            _currentAddress = null;
            if (lease.HasValue)
            {
                UnityAudioBackend.DisposeLeaseSafely(lease.Value, address ?? string.Empty, _logger);
            }
        }

        private void StopOutgoing()
        {
            StopSourceSafely(_outgoingSource);
            var lease = _outgoingLease;
            var address = _outgoingAddress;
            _outgoingLease = null;
            _outgoingDefinition = null;
            _outgoingAddress = null;
            _outgoingFadeFactor = ZeroFadeFactor;
            _outgoingStartFadeFactor = ZeroFadeFactor;
            if (lease.HasValue)
            {
                UnityAudioBackend.DisposeLeaseSafely(lease.Value, address ?? string.Empty, _logger);
            }
        }

        private static void StopSourceSafely(AudioSource? source)
        {
            if (source == null)
            {
                return;
            }

            source.Stop();
            source.resource = null;
        }

        private static void PauseSourceSafely(AudioSource? source)
        {
            if (source != null && source.resource != null)
            {
                source.Pause();
            }
        }

        private static void UnPauseSourceSafely(AudioSource? source)
        {
            if (source != null && source.resource != null)
            {
                source.UnPause();
            }
        }
    }
}
