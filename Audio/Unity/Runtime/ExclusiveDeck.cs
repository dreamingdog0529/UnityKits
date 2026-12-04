using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Audio
{
    internal sealed class ExclusiveDeck : IDisposable
    {
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;

        private readonly AudioChannel _channel;
        private readonly ILogger _logger;
        private readonly AudioSource _sourceA;
        private readonly AudioSource _sourceB;

        private AudioSource _activeSource;
        private AudioSource _outgoingSource;
        private AudioClipLease? _activeLease;
        private AudioClipLease? _outgoingLease;
        private AudioDefinition? _activeDefinition;
        private AudioDefinition? _outgoingDefinition;
        private string? _currentAddress;
        private string? _outgoingAddress;
        private int _requestVersion;
        private bool _hasActivePlayback;
        private bool _isFading;
        private float _fadeElapsedSeconds;
        private float _fadeInSeconds;
        private float _fadeOutSeconds;
        private float _activeFadeFactor = FullFadeFactor;
        private float _outgoingFadeFactor = ZeroFadeFactor;
        private float _outgoingStartFadeFactor = ZeroFadeFactor;

        public ExclusiveDeck(AudioChannel channel, AudioSource sourceA, AudioSource sourceB, ILogger logger)
        {
            _channel = channel;
            _sourceA = sourceA;
            _sourceB = sourceB;
            _sourceA.playOnAwake = false;
            _sourceB.playOnAwake = false;
            _activeSource = _sourceA;
            _outgoingSource = _sourceB;
            _logger = logger;
        }

        public AudioChannel Channel => _channel;

        public AudioSource SourceA => _sourceA;

        public AudioSource SourceB => _sourceB;

        public bool HasActivePlayback => _hasActivePlayback;

        public bool NeedsUpdate => _isFading || (_hasActivePlayback && _activeDefinition is { Loop: false });

        public bool TryReusePlayingAddress(AudioDefinition definition)
        {
            if (!_hasActivePlayback || !_activeLease.HasValue || !string.Equals(_currentAddress, definition.Address, StringComparison.Ordinal))
            {
                return false;
            }

            _requestVersion++;
            _activeDefinition = definition;
            if (_activeSource != null)
            {
                _activeSource.loop = definition.Loop;
            }

            ApplyVolume();
            return true;
        }

        public int BeginRequest() => ++_requestVersion;

        public bool IsCurrentRequest(int version) => version == _requestVersion;

        public void StartPlayback(AudioDefinition definition, AudioClipLease lease)
        {
            StopOutgoing();

            var outgoingHasClip = _hasActivePlayback && _activeSource != null && _activeSource.clip != null;
            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var fadeOutSeconds = (float)definition.FadeOut.TotalSeconds;

            if (!outgoingHasClip || fadeOutSeconds <= ZeroDurationSeconds)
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
                PlayOnActiveSource(definition, lease.Clip);
                _hasActivePlayback = true;
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Started exclusive playback '{Address}' on channel '{ChannelPath}'.", definition.Address, _channel.Path);
                }

                return;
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

            PlayOnActiveSource(definition, lease.Clip);
            ApplyOutgoingVolume();
            _hasActivePlayback = true;

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug("Started crossfade from '{PreviousAddress}' to '{Address}' on channel '{ChannelPath}' (fadeIn: {FadeIn}, fadeOut: {FadeOut}).", previousAddress, definition.Address, _channel.Path, definition.FadeIn, definition.FadeOut);
            }
        }

        public bool Tick(float deltaTime)
        {
            if (_isFading)
            {
                _fadeElapsedSeconds += deltaTime;
                var totalSeconds = Mathf.Max(_fadeInSeconds, _fadeOutSeconds);

                if (_outgoingDefinition is not null)
                {
                    _outgoingFadeFactor = _fadeOutSeconds <= ZeroDurationSeconds ? ZeroFadeFactor : _outgoingStartFadeFactor * Mathf.Clamp01(FullFadeFactor - (_fadeElapsedSeconds / _fadeOutSeconds));
                    ApplyOutgoingVolume();
                }

                if (_activeDefinition is not null)
                {
                    _activeFadeFactor = _fadeInSeconds <= ZeroDurationSeconds ? FullFadeFactor : Mathf.Clamp01(_fadeElapsedSeconds / _fadeInSeconds);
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

            if (_hasActivePlayback && _activeDefinition is { Loop: false } && (_activeSource == null || !_activeSource.isPlaying))
            {
                _hasActivePlayback = false;
                StopActiveSourceAndReleaseLease();
                _activeFadeFactor = FullFadeFactor;
                return true;
            }

            return false;
        }

        public void ApplyVolume()
        {
            ApplyActiveVolume();
            if (_isFading)
            {
                ApplyOutgoingVolume();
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

        private void PlayOnActiveSource(AudioDefinition definition, AudioClip clip)
        {
            if (_activeSource == null)
            {
                return;
            }

            _activeSource.clip = clip;
            _activeSource.loop = definition.Loop;
            ApplyActiveVolume();
            _activeSource.Play();
        }

        private void ApplyActiveVolume()
        {
            if (_activeSource != null && _activeDefinition is not null)
            {
                _activeSource.volume = _channel.EffectiveVolumeValue * _activeDefinition.Volume * _activeFadeFactor;
            }
        }

        private void ApplyOutgoingVolume()
        {
            if (_outgoingSource != null && _outgoingDefinition is not null)
            {
                _outgoingSource.volume = _channel.EffectiveVolumeValue * _outgoingDefinition.Volume * _outgoingFadeFactor;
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
                AudioEngine.DisposeLeaseSafely(lease.Value, address ?? string.Empty, _logger);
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
                AudioEngine.DisposeLeaseSafely(lease.Value, address ?? string.Empty, _logger);
            }
        }

        private static void StopSourceSafely(AudioSource? source)
        {
            if (source == null)
            {
                return;
            }

            source.Stop();
            source.clip = null;
        }
    }
}
