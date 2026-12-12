using System;
using Godot;
using Microsoft.Extensions.Logging;

namespace UnityKits.Audio.Godot.Internal
{
    internal sealed class GodotExclusiveDeck : IDisposable
    {
        private const float ZeroFadeFactor = 0f;
        private const float FullFadeFactor = 1f;
        private const float ZeroDurationSeconds = 0f;
        private const long InvalidGeneration = 0;

        private readonly AudioChannel _channel;
        private readonly int _deckIndex;
        private readonly ILogger _logger;
        private readonly AudioStreamPlayer _playerA;
        private readonly AudioStreamPlayer _playerB;
        private readonly Func<AudioChannel, StringName> _busResolver;

        private AudioStreamPlayer _activePlayer;
        private AudioStreamPlayer _outgoingPlayer;
        private GodotAudioStreamLease? _activeLease;
        private GodotAudioStreamLease? _outgoingLease;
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

        public GodotExclusiveDeck(
            AudioChannel channel,
            int deckIndex,
            AudioStreamPlayer playerA,
            AudioStreamPlayer playerB,
            Func<AudioChannel, StringName> busResolver,
            ILogger logger
        )
        {
            _channel = channel;
            _deckIndex = deckIndex;
            _playerA = playerA;
            _playerB = playerB;
            _busResolver = busResolver;
            _playerA.Autoplay = false;
            _playerB.Autoplay = false;
            _activePlayer = _playerA;
            _outgoingPlayer = _playerB;
            _logger = logger;
            _isPaused = channel.IsEffectivelyPaused;
        }

        public AudioChannel Channel => _channel;

        public int DeckIndex => _deckIndex;

        public bool HasActivePlayback => _hasActivePlayback;

        public bool NeedsUpdate => !_isPaused && (_isFading || _hasActivePlayback);

        public bool TryReusePlayingAddress(AudioDefinition definition, out long generation)
        {
            if (
                !_hasActivePlayback
                || !_activeLease.HasValue
                || !GodotObject.IsInstanceValid(_activePlayer)
                || (!_isPaused && !_activePlayer.Playing && _activeDefinition is not { Loop: true })
                || !string.Equals(_currentAddress, definition.Address, StringComparison.Ordinal)
            )
            {
                generation = InvalidGeneration;
                return false;
            }

            _requestVersion++;
            _activeDefinition = definition;
            _activePlayer.Bus = _busResolver(_channel);

            ApplyState();
            generation = _generation;
            return true;
        }

        public int BeginRequest() => ++_requestVersion;

        public bool IsCurrentRequest(int version) => version == _requestVersion;

        public long StartPlayback(AudioDefinition definition, GodotAudioStreamLease lease)
        {
            StopOutgoing();

            var outgoingHasStream =
                _hasActivePlayback && GodotObject.IsInstanceValid(_activePlayer) && _activePlayer.Stream is not null;
            var fadeInSeconds = (float)definition.FadeIn.TotalSeconds;
            var fadeOutSeconds = (float)definition.FadeOut.TotalSeconds;

            if (!outgoingHasStream || fadeOutSeconds <= ZeroDurationSeconds)
            {
                StopActivePlayerAndReleaseLease();
                _activeLease = lease;
                _activeDefinition = definition;
                _currentAddress = definition.Address;
                _fadeInSeconds = fadeInSeconds;
                _fadeOutSeconds = ZeroDurationSeconds;
                _fadeElapsedSeconds = ZeroDurationSeconds;
                _isFading = fadeInSeconds > ZeroDurationSeconds;
                _activeFadeFactor = _isFading ? ZeroFadeFactor : FullFadeFactor;
                PlayOnActivePlayer(definition, lease.Stream);
                _hasActivePlayback = true;
                _generation++;

                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    GodotAudioLog.ExclusiveStarted(_logger, definition.Address, _channel.Path);
                }

                return _generation;
            }

            var previousAddress = _currentAddress;
            (_activePlayer, _outgoingPlayer) = (_outgoingPlayer, _activePlayer);
            GodotAudioPlayerUtility.StopAndClearPlayer(_activePlayer);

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

            PlayOnActivePlayer(definition, lease.Stream);
            ApplyOutgoingState();
            _hasActivePlayback = true;
            _generation++;

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                GodotAudioLog.ExclusiveCrossfadeStarted(
                    _logger,
                    previousAddress ?? string.Empty,
                    definition.Address,
                    _channel.Path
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

            return GodotObject.IsInstanceValid(_activePlayer)
                && (_activeDefinition is { Loop: true } || _activePlayer.Playing);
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
            // Exclusive 再生は 2D 固定のため位置更新は無視する。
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
                var totalSeconds = Math.Max(_fadeInSeconds, _fadeOutSeconds);

                if (_outgoingDefinition is not null)
                {
                    _outgoingFadeFactor =
                        _fadeOutSeconds <= ZeroDurationSeconds
                            ? ZeroFadeFactor
                            : _outgoingStartFadeFactor
                                * Math.Clamp(
                                    FullFadeFactor - (_fadeElapsedSeconds / _fadeOutSeconds),
                                    ZeroFadeFactor,
                                    FullFadeFactor
                                );
                    ApplyOutgoingVolume();
                }

                if (_activeDefinition is not null)
                {
                    _activeFadeFactor =
                        _fadeInSeconds <= ZeroDurationSeconds
                            ? FullFadeFactor
                            : Math.Clamp(_fadeElapsedSeconds / _fadeInSeconds, ZeroFadeFactor, FullFadeFactor);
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

            if (_hasActivePlayback)
            {
                var isActiveValid = GodotObject.IsInstanceValid(_activePlayer);
                if (!isActiveValid || !_activePlayer.Playing)
                {
                    if (isActiveValid && _activeDefinition is { Loop: true } && _activePlayer.Stream is not null)
                    {
                        _activePlayer.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);
                        ApplyActiveState();
                        return false;
                    }

                    _hasActivePlayback = false;
                    _isFading = false;
                    StopOutgoing();
                    StopActivePlayerAndReleaseLease();
                    _activeFadeFactor = FullFadeFactor;
                    return true;
                }
            }

            return false;
        }

        public void RefreshBus()
        {
            var bus = _busResolver(_channel);
            if (GodotObject.IsInstanceValid(_activePlayer))
            {
                _activePlayer.Bus = bus;
            }

            if (GodotObject.IsInstanceValid(_outgoingPlayer))
            {
                _outgoingPlayer.Bus = bus;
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
                    SetPlayerPausedSafely(_activePlayer, shouldPause);
                    if (_isFading)
                    {
                        SetPlayerPausedSafely(_outgoingPlayer, shouldPause);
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
            StopActivePlayerAndReleaseLease();

            GodotAudioPlayerUtility.StopAndClearPlayer(_playerA);
            GodotAudioPlayerUtility.StopAndClearPlayer(_playerB);
            _activePlayer = _playerA;
            _outgoingPlayer = _playerB;
            _activeFadeFactor = FullFadeFactor;
            _outgoingFadeFactor = ZeroFadeFactor;
            _outgoingStartFadeFactor = ZeroFadeFactor;
        }

        public void Dispose() => Stop();

        private void PlayOnActivePlayer(AudioDefinition definition, AudioStream stream)
        {
            if (!GodotObject.IsInstanceValid(_activePlayer))
            {
                return;
            }

            _activePlayer.Stream = stream;
            _activePlayer.Bus = _busResolver(_channel);
            ApplyActiveState();
            _activePlayer.StreamPaused = false;
            _activePlayer.Play(GodotAudioPlayerUtility.PlaybackStartPositionSeconds);

            _isPaused = _channel.IsEffectivelyPaused;
            if (_isPaused)
            {
                _activePlayer.StreamPaused = true;
            }
        }

        private void ApplyActiveState()
        {
            if (!GodotObject.IsInstanceValid(_activePlayer) || _activeDefinition is null)
            {
                return;
            }

            ApplyActiveVolume();
            _activePlayer.PitchScale = GodotAudioPlayerUtility.ClampPitchScale(
                _channel.EffectivePitch * _activeDefinition.Pitch
            );
        }

        private void ApplyActiveVolume()
        {
            if (!GodotObject.IsInstanceValid(_activePlayer) || _activeDefinition is null)
            {
                return;
            }

            var linear = _channel.EffectiveVolume * _activeDefinition.Volume * _activeFadeFactor;
            _activePlayer.VolumeDb = GodotAudioPlayerUtility.LinearToVolumeDb(linear);
        }

        private void ApplyOutgoingState()
        {
            if (!GodotObject.IsInstanceValid(_outgoingPlayer) || _outgoingDefinition is null)
            {
                return;
            }

            ApplyOutgoingVolume();
            _outgoingPlayer.PitchScale = GodotAudioPlayerUtility.ClampPitchScale(
                _channel.EffectivePitch * _outgoingDefinition.Pitch
            );
        }

        private void ApplyOutgoingVolume()
        {
            if (!GodotObject.IsInstanceValid(_outgoingPlayer) || _outgoingDefinition is null)
            {
                return;
            }

            var linear = _channel.EffectiveVolume * _outgoingDefinition.Volume * _outgoingFadeFactor;
            _outgoingPlayer.VolumeDb = GodotAudioPlayerUtility.LinearToVolumeDb(linear);
        }

        private void StopActivePlayerAndReleaseLease()
        {
            GodotAudioPlayerUtility.StopAndClearPlayer(_activePlayer);
            var lease = _activeLease;
            var address = _currentAddress ?? string.Empty;
            _activeLease = null;
            _activeDefinition = null;
            _currentAddress = null;
            GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, address);
        }

        private void StopOutgoing()
        {
            GodotAudioPlayerUtility.StopAndClearPlayer(_outgoingPlayer);
            var lease = _outgoingLease;
            var address = _outgoingAddress ?? string.Empty;
            _outgoingLease = null;
            _outgoingDefinition = null;
            _outgoingAddress = null;
            _outgoingFadeFactor = ZeroFadeFactor;
            _outgoingStartFadeFactor = ZeroFadeFactor;
            GodotAudioPlayerUtility.DisposeLeaseSafely(lease, _logger, address);
        }

        private static void SetPlayerPausedSafely(AudioStreamPlayer? player, bool paused)
        {
            if (player is not null && GodotObject.IsInstanceValid(player))
            {
                player.StreamPaused = paused;
            }
        }
    }
}
