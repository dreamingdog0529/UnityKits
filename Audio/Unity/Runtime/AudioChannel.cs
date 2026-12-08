using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace UnityKits.Audio
{
    public abstract class AudioChannel
    {
        private const float MinVolume = AudioDefinition.MinVolume;
        private const float MaxVolume = AudioDefinition.MaxVolume;
        private const float DefaultVolume = AudioDefinition.DefaultVolume;
        private const float DefaultPitch = AudioDefinition.DefaultPitch;
        private const int InitialVolumeScopeCapacity = 2;

        private readonly List<AudioChannel> _children = new();
        private readonly ReadOnlyCollection<AudioChannel> _readOnlyChildren;

        private IAudioPlaybackBackend? _backend;
        private List<VolumeScopeHandle>? _volumeScopes;

        private float _volume;
        private float _effectiveVolume;
        private bool _explicitMuted;
        private int _muteScopeCount;
        private bool _isMuted;
        private bool _isEffectivelyMuted;
        private bool _explicitPaused;
        private int _pauseScopeCount;
        private bool _isPaused;
        private bool _isEffectivelyPaused;
        private float _pitch;
        private float _effectivePitch;
        private bool _isPlaying;
        private string? _currentAddress;
        private bool _disposed;

        protected AudioChannel(string name, AudioChannel? parent)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (parent is not null && string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("Channel name must not be empty or whitespace.", nameof(name));
            }

            Name = name;
            Parent = parent;
            Path = parent is null || string.IsNullOrEmpty(parent.Path) ? name : $"{parent.Path}.{name}";
            _readOnlyChildren = _children.AsReadOnly();

            _volume = DefaultVolume;
            _pitch = DefaultPitch;
            _isEffectivelyMuted = parent is not null && parent._isEffectivelyMuted;
            _effectiveVolume = _isEffectivelyMuted
                ? MinVolume
                : (parent is not null ? parent._effectiveVolume : DefaultVolume);
            _isEffectivelyPaused = parent is not null && parent._isEffectivelyPaused;
            _effectivePitch = parent is not null ? parent._effectivePitch : DefaultPitch;

            parent?._children.Add(this);
        }

        public string Name { get; }

        public string Path { get; }

        public AudioChannel? Parent { get; }

        public IReadOnlyList<AudioChannel> Children => _readOnlyChildren;

        public float Volume => _volume;

        public float EffectiveVolume => _effectiveVolume;

        public bool IsMuted => _isMuted;

        public bool IsEffectivelyMuted => _isEffectivelyMuted;

        public bool IsPaused => _isPaused;

        public bool IsEffectivelyPaused => _isEffectivelyPaused;

        public float Pitch => _pitch;

        public float EffectivePitch => _effectivePitch;

        public bool IsPlaying => _isPlaying;

        public string? CurrentAddress => _currentAddress;

        public event Action<float>? VolumeChanged;

        public event Action<float>? EffectiveVolumeChanged;

        public event Action<bool>? IsMutedChanged;

        public event Action<bool>? IsEffectivelyMutedChanged;

        public event Action<bool>? IsPausedChanged;

        public event Action<bool>? IsEffectivelyPausedChanged;

        public event Action<float>? PitchChanged;

        public event Action<float>? EffectivePitchChanged;

        public event Action<bool>? IsPlayingChanged;

        public event Action<string?>? CurrentAddressChanged;

        public event Action<AudioPlaybackEvent>? Played;

        public event Action? Stopped;

        internal IReadOnlyList<AudioChannel> RawChildren => _children;

        public void SetVolume(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume))
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be a finite number.");
            }

            if (_disposed)
            {
                return;
            }

            var clamped = ClampVolume(volume);
            if (_volume == clamped)
            {
                return;
            }

            _volume = clamped;
            PropagateEffectiveState(volumeChanged: true);
        }

        public void SetMuted(bool muted)
        {
            if (_disposed)
            {
                return;
            }

            _explicitMuted = muted;
            UpdateMutedState();
        }

        public void Mute() => SetMuted(true);

        public void Unmute() => SetMuted(false);

        public void SetPaused(bool paused)
        {
            if (_disposed)
            {
                return;
            }

            _explicitPaused = paused;
            UpdatePausedState();
        }

        public void Pause() => SetPaused(true);

        public void Resume() => SetPaused(false);

        public void SetPitch(float pitch)
        {
            if (float.IsNaN(pitch) || float.IsInfinity(pitch) || pitch <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be a finite positive number.");
            }

            if (_disposed)
            {
                return;
            }

            if (_pitch == pitch)
            {
                return;
            }

            _pitch = pitch;
            PropagateEffectiveState(pitchChanged: true);
        }

        public void Reset()
        {
            if (_disposed)
            {
                return;
            }

            var volumeChanged = _volume != DefaultVolume;
            var pitchChanged = _pitch != DefaultPitch;
            _volume = DefaultVolume;
            _pitch = DefaultPitch;
            _explicitMuted = false;
            _explicitPaused = false;

            var nextMuted = _muteScopeCount > 0;
            var mutedChanged = _isMuted != nextMuted;
            _isMuted = nextMuted;

            var nextPaused = _pauseScopeCount > 0;
            var pausedChanged = _isPaused != nextPaused;
            _isPaused = nextPaused;

            PropagateEffectiveState(
                volumeChanged: volumeChanged,
                pitchChanged: pitchChanged,
                mutedChanged: mutedChanged,
                pausedChanged: pausedChanged
            );
        }

        public IDisposable MuteScope()
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _muteScopeCount++;
            UpdateMutedState();
            return new MuteScopeHandle(this);
        }

        public IDisposable PauseScope()
        {
            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            _pauseScopeCount++;
            UpdatePausedState();
            return new PauseScopeHandle(this);
        }

        public IDisposable VolumeScope(float multiplier)
        {
            if (float.IsNaN(multiplier) || float.IsInfinity(multiplier) || multiplier < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(multiplier),
                    multiplier,
                    "Volume scope multiplier must be a finite non-negative number."
                );
            }

            if (_disposed)
            {
                return NoOpDisposable.Instance;
            }

            var handle = new VolumeScopeHandle(this, multiplier == 0f ? 0f : multiplier);
            _volumeScopes ??= new List<VolumeScopeHandle>(InitialVolumeScopeCapacity);
            _volumeScopes.Add(handle);
            PropagateEffectiveState();
            return handle;
        }

        public void Stop() => _backend?.Stop(this);

        internal void AttachBackend(IAudioPlaybackBackend backend) => _backend = backend;

        internal void DetachBackend() => _backend = null;

        internal void SetPlaying(bool isPlaying)
        {
            if (_disposed || _isPlaying == isPlaying)
            {
                return;
            }

            _isPlaying = isPlaying;
            IsPlayingChanged?.Invoke(isPlaying);
        }

        internal void SetCurrentAddress(string? address)
        {
            if (_disposed || string.Equals(_currentAddress, address, StringComparison.Ordinal))
            {
                return;
            }

            _currentAddress = address;
            CurrentAddressChanged?.Invoke(address);
        }

        internal void NotifyPlayed(AudioPlaybackEvent playbackEvent)
        {
            if (_disposed)
            {
                return;
            }

            Played?.Invoke(playbackEvent);
        }

        internal void NotifyStopped()
        {
            if (_disposed)
            {
                return;
            }

            Stopped?.Invoke();
        }

        internal void DisposeInternal()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _backend = null;
            _volumeScopes?.Clear();
            VolumeChanged = null;
            EffectiveVolumeChanged = null;
            IsMutedChanged = null;
            IsEffectivelyMutedChanged = null;
            IsPausedChanged = null;
            IsEffectivelyPausedChanged = null;
            PitchChanged = null;
            EffectivePitchChanged = null;
            IsPlayingChanged = null;
            CurrentAddressChanged = null;
            Played = null;
            Stopped = null;
        }

        private void UpdateMutedState()
        {
            var nextMuted = _explicitMuted || _muteScopeCount > 0;
            var mutedChanged = _isMuted != nextMuted;
            _isMuted = nextMuted;
            PropagateEffectiveState(mutedChanged: mutedChanged);
        }

        private void UpdatePausedState()
        {
            var nextPaused = _explicitPaused || _pauseScopeCount > 0;
            var pausedChanged = _isPaused != nextPaused;
            _isPaused = nextPaused;
            PropagateEffectiveState(pausedChanged: pausedChanged);
        }

        private void ReleaseMuteScope()
        {
            if (_disposed || _muteScopeCount <= 0)
            {
                return;
            }

            _muteScopeCount--;
            UpdateMutedState();
        }

        private void ReleasePauseScope()
        {
            if (_disposed || _pauseScopeCount <= 0)
            {
                return;
            }

            _pauseScopeCount--;
            UpdatePausedState();
        }

        private void ReleaseVolumeScope(VolumeScopeHandle handle)
        {
            if (_disposed || _volumeScopes is null)
            {
                return;
            }

            if (_volumeScopes.Remove(handle))
            {
                PropagateEffectiveState();
            }
        }

        private float ComputeScopeVolumeMultiplier()
        {
            if (_volumeScopes is null || _volumeScopes.Count == 0)
            {
                return MaxVolume;
            }

            var product = MaxVolume;
            for (var i = 0; i < _volumeScopes.Count; i++)
            {
                product *= _volumeScopes[i].Multiplier;
            }

            return product;
        }

        private void PropagateEffectiveState(
            bool volumeChanged = false,
            bool pitchChanged = false,
            bool mutedChanged = false,
            bool pausedChanged = false
        )
        {
            var parentEffectiveVolume = Parent is not null ? Parent._effectiveVolume : MaxVolume;
            var parentEffectivelyMuted = Parent is not null && Parent._isEffectivelyMuted;
            var parentEffectivelyPaused = Parent is not null && Parent._isEffectivelyPaused;
            var parentEffectivePitch = Parent is not null ? Parent._effectivePitch : DefaultPitch;

            PropagateFromParent(
                parentEffectiveVolume,
                parentEffectivelyMuted,
                parentEffectivelyPaused,
                parentEffectivePitch,
                volumeChanged,
                pitchChanged,
                mutedChanged,
                pausedChanged
            );
        }

        private void PropagateFromParent(
            float parentEffectiveVolume,
            bool parentEffectivelyMuted,
            bool parentEffectivelyPaused,
            float parentEffectivePitch,
            bool directVolumeChanged = false,
            bool directPitchChanged = false,
            bool directMutedChanged = false,
            bool directPausedChanged = false
        )
        {
            var effectiveMuted = _isMuted || parentEffectivelyMuted;
            var effectiveVolume = effectiveMuted
                ? MinVolume
                : ClampVolume(_volume * ComputeScopeVolumeMultiplier() * parentEffectiveVolume);
            var effectivePaused = _isPaused || parentEffectivelyPaused;
            var effectivePitch = ClampEffectivePitch(_pitch * parentEffectivePitch);

            var volumeChanged = _effectiveVolume != effectiveVolume;
            var mutedChanged = _isEffectivelyMuted != effectiveMuted;
            var pausedChanged = _isEffectivelyPaused != effectivePaused;
            var pitchChanged = _effectivePitch != effectivePitch;
            var effectiveChanged = volumeChanged || mutedChanged || pausedChanged || pitchChanged;

            if (effectiveChanged)
            {
                _effectiveVolume = effectiveVolume;
                _isEffectivelyMuted = effectiveMuted;
                _isEffectivelyPaused = effectivePaused;
                _effectivePitch = effectivePitch;
            }

            var directVolume = _volume;
            var directPitch = _pitch;
            var directMuted = _isMuted;
            var directPaused = _isPaused;

            if (directVolumeChanged)
            {
                VolumeChanged?.Invoke(directVolume);
            }

            if (!_disposed && directPitchChanged)
            {
                PitchChanged?.Invoke(directPitch);
            }

            if (!_disposed && directMutedChanged)
            {
                IsMutedChanged?.Invoke(directMuted);
            }

            if (!_disposed && directPausedChanged)
            {
                IsPausedChanged?.Invoke(directPaused);
            }

            if (_disposed || !effectiveChanged)
            {
                return;
            }

            if (mutedChanged)
            {
                IsEffectivelyMutedChanged?.Invoke(effectiveMuted);
            }

            if (!_disposed && volumeChanged)
            {
                EffectiveVolumeChanged?.Invoke(effectiveVolume);
            }

            if (!_disposed && pausedChanged)
            {
                IsEffectivelyPausedChanged?.Invoke(effectivePaused);
            }

            if (!_disposed && pitchChanged)
            {
                EffectivePitchChanged?.Invoke(effectivePitch);
            }

            if (_disposed)
            {
                return;
            }

            _backend?.OnChannelEffectiveStateChanged(this);

            for (var i = 0; i < _children.Count; i++)
            {
                if (_disposed)
                {
                    return;
                }

                _children[i]
                    .PropagateFromParent(_effectiveVolume, _isEffectivelyMuted, _isEffectivelyPaused, _effectivePitch);
            }
        }

        private static float ClampVolume(float volume)
        {
            if (volume <= MinVolume)
            {
                return MinVolume;
            }

            return volume >= MaxVolume ? MaxVolume : volume;
        }

        private static float ClampEffectivePitch(float pitch)
        {
            if (float.IsPositiveInfinity(pitch))
            {
                return float.MaxValue;
            }

            return pitch <= 0f ? float.Epsilon : pitch;
        }

        private sealed class MuteScopeHandle : IDisposable
        {
            private AudioChannel? _channel;

            public MuteScopeHandle(AudioChannel channel)
            {
                _channel = channel;
            }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                channel?.ReleaseMuteScope();
            }
        }

        private sealed class PauseScopeHandle : IDisposable
        {
            private AudioChannel? _channel;

            public PauseScopeHandle(AudioChannel channel)
            {
                _channel = channel;
            }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                channel?.ReleasePauseScope();
            }
        }

        private sealed class VolumeScopeHandle : IDisposable
        {
            private AudioChannel? _channel;

            public VolumeScopeHandle(AudioChannel channel, float multiplier)
            {
                _channel = channel;
                Multiplier = multiplier;
            }

            public float Multiplier { get; }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                channel?.ReleaseVolumeScope(this);
            }
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
