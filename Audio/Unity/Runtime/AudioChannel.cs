using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace UnityKits.Audio
{
    public abstract class AudioChannel
    {
        private const float MinVolume = 0f;
        private const float MaxVolume = 1f;
        private const float DefaultVolume = 1f;
        private const float DefaultPitch = 1f;

        private readonly List<AudioChannel> _children = new();
        private readonly ReadOnlyCollection<AudioChannel> _readOnlyChildren;

        private IAudioPlaybackBackend? _backend;
        private List<VolumeScopeEntry>? _volumeScopes;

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

        public AudioChannel SetVolume(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume))
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "Volume must be a finite number.");
            }

            if (_disposed)
            {
                return this;
            }

            var clamped = ClampVolume(volume);
            if (_volume == clamped)
            {
                return this;
            }

            _volume = clamped;
            VolumeChanged?.Invoke(clamped);
            PropagateEffectiveState();
            return this;
        }

        public AudioChannel SetMuted(bool muted)
        {
            if (_disposed)
            {
                return this;
            }

            _explicitMuted = muted;
            UpdateMutedState();
            return this;
        }

        public AudioChannel Mute() => SetMuted(true);

        public AudioChannel Unmute() => SetMuted(false);

        public AudioChannel SetPaused(bool paused)
        {
            if (_disposed)
            {
                return this;
            }

            _explicitPaused = paused;
            UpdatePausedState();
            return this;
        }

        public AudioChannel Pause() => SetPaused(true);

        public AudioChannel Resume() => SetPaused(false);

        public AudioChannel SetPitch(float pitch)
        {
            if (float.IsNaN(pitch) || float.IsInfinity(pitch) || pitch <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(pitch), pitch, "Pitch must be a finite positive number.");
            }

            if (_disposed)
            {
                return this;
            }

            if (_pitch == pitch)
            {
                return this;
            }

            _pitch = pitch;
            PitchChanged?.Invoke(pitch);
            PropagateEffectiveState();
            return this;
        }

        public AudioChannel Reset()
        {
            if (_disposed)
            {
                return this;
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

            if (volumeChanged)
            {
                VolumeChanged?.Invoke(DefaultVolume);
            }

            if (pitchChanged)
            {
                PitchChanged?.Invoke(DefaultPitch);
            }

            if (mutedChanged)
            {
                IsMutedChanged?.Invoke(nextMuted);
            }

            if (pausedChanged)
            {
                IsPausedChanged?.Invoke(nextPaused);
            }

            PropagateEffectiveState();
            return this;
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

            var entry = new VolumeScopeEntry(multiplier == 0f ? 0f : multiplier);
            _volumeScopes ??= new List<VolumeScopeEntry>(2);
            _volumeScopes.Add(entry);
            PropagateEffectiveState();
            return new VolumeScopeHandle(this, entry);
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
            if (_isMuted != nextMuted)
            {
                _isMuted = nextMuted;
                IsMutedChanged?.Invoke(nextMuted);
            }

            PropagateEffectiveState();
        }

        private void UpdatePausedState()
        {
            var nextPaused = _explicitPaused || _pauseScopeCount > 0;
            if (_isPaused != nextPaused)
            {
                _isPaused = nextPaused;
                IsPausedChanged?.Invoke(nextPaused);
            }

            PropagateEffectiveState();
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

        private void ReleaseVolumeScope(VolumeScopeEntry entry)
        {
            if (_disposed || _volumeScopes is null)
            {
                return;
            }

            if (_volumeScopes.Remove(entry))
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

        private void PropagateEffectiveState()
        {
            var parentEffectiveVolume = Parent is not null ? Parent._effectiveVolume : MaxVolume;
            var parentEffectivelyMuted = Parent is not null && Parent._isEffectivelyMuted;
            var parentEffectivelyPaused = Parent is not null && Parent._isEffectivelyPaused;
            var parentEffectivePitch = Parent is not null ? Parent._effectivePitch : DefaultPitch;

            PropagateFromParent(
                parentEffectiveVolume,
                parentEffectivelyMuted,
                parentEffectivelyPaused,
                parentEffectivePitch
            );
        }

        private void PropagateFromParent(
            float parentEffectiveVolume,
            bool parentEffectivelyMuted,
            bool parentEffectivelyPaused,
            float parentEffectivePitch
        )
        {
            var effectiveMuted = _isMuted || parentEffectivelyMuted;
            var effectiveVolume = effectiveMuted
                ? MinVolume
                : ClampVolume(_volume * ComputeScopeVolumeMultiplier() * parentEffectiveVolume);
            var effectivePaused = _isPaused || parentEffectivelyPaused;
            var effectivePitch = _pitch * parentEffectivePitch;

            var volumeChanged = _effectiveVolume != effectiveVolume;
            var mutedChanged = _isEffectivelyMuted != effectiveMuted;
            var pausedChanged = _isEffectivelyPaused != effectivePaused;
            var pitchChanged = _effectivePitch != effectivePitch;

            if (!volumeChanged && !mutedChanged && !pausedChanged && !pitchChanged)
            {
                return;
            }

            _effectiveVolume = effectiveVolume;
            _isEffectivelyMuted = effectiveMuted;
            _isEffectivelyPaused = effectivePaused;
            _effectivePitch = effectivePitch;

            if (mutedChanged)
            {
                IsEffectivelyMutedChanged?.Invoke(effectiveMuted);
            }

            if (volumeChanged)
            {
                EffectiveVolumeChanged?.Invoke(effectiveVolume);
            }

            if (pausedChanged)
            {
                IsEffectivelyPausedChanged?.Invoke(effectivePaused);
            }

            if (pitchChanged)
            {
                EffectivePitchChanged?.Invoke(effectivePitch);
            }

            _backend?.OnChannelEffectiveStateChanged(this);

            for (var i = 0; i < _children.Count; i++)
            {
                _children[i].PropagateFromParent(effectiveVolume, effectiveMuted, effectivePaused, effectivePitch);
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

        private sealed class VolumeScopeEntry
        {
            public VolumeScopeEntry(float multiplier)
            {
                Multiplier = multiplier;
            }

            public float Multiplier { get; }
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
            private VolumeScopeEntry? _entry;

            public VolumeScopeHandle(AudioChannel channel, VolumeScopeEntry entry)
            {
                _channel = channel;
                _entry = entry;
            }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                var entry = Interlocked.Exchange(ref _entry, null);
                if (channel is not null && entry is not null)
                {
                    channel.ReleaseVolumeScope(entry);
                }
            }
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
