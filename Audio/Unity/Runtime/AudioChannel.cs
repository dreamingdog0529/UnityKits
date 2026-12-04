using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using R3;

namespace UnityKits.Audio
{
    // Intentionally does not implement IDisposable publicly: disposing a single node would corrupt tree propagation, so lifetime is owned exclusively by Audio<TChannels>.
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Lifetime is owned by Audio<TChannels> via internal disposal to prevent partial tree corruption.")]
    public abstract partial class AudioChannel
    {
        private const float MinVolume = 0f;
        private const float MaxVolume = 1f;
        private const float DefaultVolume = 1f;

        private readonly List<AudioChannel> _children = new();
        private readonly ReadOnlyCollection<AudioChannel> _readOnlyChildren;
        private readonly ReactiveProperty<float> _volume;
        private readonly ReactiveProperty<bool> _isMuted;
        private readonly ReactiveProperty<float> _effectiveVolume;
        private readonly ReactiveProperty<bool> _isEffectivelyMuted;

        private float _volumeValue;
        private bool _isMutedValue;
        private float _effectiveVolumeValue;
        private bool _isEffectivelyMutedValue;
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

            _volumeValue = DefaultVolume;
            _isMutedValue = false;
            _isEffectivelyMutedValue = parent is not null && parent._isEffectivelyMutedValue;
            _effectiveVolumeValue = _isEffectivelyMutedValue ? MinVolume : (parent is not null ? parent._effectiveVolumeValue : DefaultVolume);

            _volume = new ReactiveProperty<float>(_volumeValue);
            _isMuted = new ReactiveProperty<bool>(_isMutedValue);
            _effectiveVolume = new ReactiveProperty<float>(_effectiveVolumeValue);
            _isEffectivelyMuted = new ReactiveProperty<bool>(_isEffectivelyMutedValue);

            parent?._children.Add(this);
        }

        public string Name { get; }

        public string Path { get; }

        public AudioChannel? Parent { get; }

        public IReadOnlyList<AudioChannel> Children => _readOnlyChildren;

        public ReadOnlyReactiveProperty<float> Volume => _volume;

        public ReadOnlyReactiveProperty<float> EffectiveVolume => _effectiveVolume;

        public ReadOnlyReactiveProperty<bool> IsMuted => _isMuted;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyMuted => _isEffectivelyMuted;

        internal float EffectiveVolumeValue => _effectiveVolumeValue;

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

            var clamped = volume < MinVolume ? MinVolume : (volume > MaxVolume ? MaxVolume : volume);
            if (clamped == MinVolume)
            {
                clamped = MinVolume;
            }

            _volumeValue = clamped;
            _volume.Value = clamped;
            PropagateEffectiveState();
        }

        public void SetMuted(bool muted)
        {
            if (_disposed)
            {
                return;
            }

            _isMutedValue = muted;
            _isMuted.Value = muted;
            PropagateEffectiveState();
        }

        internal void DisposeInternal()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            DisposePlayback();
            _volume.Dispose();
            _isMuted.Dispose();
            _effectiveVolume.Dispose();
            _isEffectivelyMuted.Dispose();
        }

        // Propagates synchronously top-down instead of wiring R3 CombineLatest subscriptions per parent edge, avoiding subscription allocations, glitches, and disposal-order hazards.
        private void PropagateEffectiveState()
        {
            var parentEffectiveVolume = Parent is not null ? Parent._effectiveVolumeValue : MaxVolume;
            var parentEffectivelyMuted = Parent is not null && Parent._isEffectivelyMutedValue;
            PropagateFromParent(parentEffectiveVolume, parentEffectivelyMuted);
        }

        private void PropagateFromParent(float parentEffectiveVolume, bool parentEffectivelyMuted)
        {
            var effectiveMuted = _isMutedValue || parentEffectivelyMuted;
            var effectiveVolume = effectiveMuted ? MinVolume : _volumeValue * parentEffectiveVolume;

            var volumeChanged = _effectiveVolumeValue != effectiveVolume;
            var mutedChanged = _isEffectivelyMutedValue != effectiveMuted;
            if (!volumeChanged && !mutedChanged)
            {
                return;
            }

            _effectiveVolumeValue = effectiveVolume;
            _isEffectivelyMutedValue = effectiveMuted;

            if (mutedChanged)
            {
                _isEffectivelyMuted.Value = effectiveMuted;
            }

            if (volumeChanged)
            {
                _effectiveVolume.Value = effectiveVolume;
                OnEffectiveVolumeChanged();
            }

            for (var i = 0; i < _children.Count; i++)
            {
                _children[i].PropagateFromParent(effectiveVolume, effectiveMuted);
            }
        }

        partial void OnEffectiveVolumeChanged();

        partial void DisposePlayback();
    }
}
