using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Audio
{
    // チャンネルごとの音量とミュートの状態。自分の音量とミュートを持ち、親の実効値を購読して実効値を再計算する。
    // 実効音量は祖先の音量の積で、実効ミュートは親子の論理和である
    public sealed class AudioChannelState : IAudioChannelState, IDisposable
    {
        private readonly List<IDisposable> _subscriptions = new();
        private readonly ReactiveProperty<float> _volume = new(1f);
        private readonly ReactiveProperty<bool> _isMuted = new(false);
        private readonly ReactiveProperty<float> _effectiveVolume;
        private readonly ReactiveProperty<bool> _isEffectivelyMuted;

        public AudioChannelState(IAudioChannel channel, AudioChannelState parentState)
        {
            Channel = channel ?? throw new ArgumentNullException(nameof(channel));
            ParentState = parentState;

            _effectiveVolume = new ReactiveProperty<float>(ComputeEffectiveVolume());
            _isEffectivelyMuted = new ReactiveProperty<bool>(ComputeEffectivelyMuted());
            _subscriptions.Add(_volume.Subscribe(_ => RefreshEffectiveVolume()));
            _subscriptions.Add(_isMuted.Subscribe(_ => RefreshEffectiveVolume()));
            _subscriptions.Add(_isMuted.Subscribe(_ => RefreshEffectivelyMuted()));
            if (parentState != null)
            {
                _subscriptions.Add(parentState.EffectiveVolume.Subscribe(_ => RefreshEffectiveVolume()));
                _subscriptions.Add(parentState.IsEffectivelyMuted.Subscribe(_ => RefreshEffectivelyMuted()));
            }
        }

        public IAudioChannel Channel { get; }

        public AudioChannelState ParentState { get; }

        public IAudioChannel Parent => Channel.Parent;

        public ReadOnlyReactiveProperty<float> Volume => _volume;

        public ReadOnlyReactiveProperty<float> EffectiveVolume => _effectiveVolume;

        public ReadOnlyReactiveProperty<bool> IsMuted => _isMuted;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyMuted => _isEffectivelyMuted;

        public void SetVolume(float volume) => _volume.Value = ValidateVolume(volume);

        public void SetMuted(bool muted) => _isMuted.Value = muted;

        public void Dispose()
        {
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
            _volume.Dispose();
            _isMuted.Dispose();
            _effectiveVolume.Dispose();
            _isEffectivelyMuted.Dispose();
        }

        private static float ValidateVolume(float volume)
        {
            if (float.IsNaN(volume) || float.IsInfinity(volume))
            {
                throw new ArgumentOutOfRangeException(nameof(volume), volume, "有限の値で指定してください");
            }

            if (volume < 0f)
            {
                return 0f;
            }

            if (volume > 1f)
            {
                return 1f;
            }

            return volume;
        }

        private float ComputeEffectiveVolume()
        {
            var own = _isMuted.CurrentValue ? 0f : _volume.CurrentValue;
            return ParentState == null ? own : own * ParentState.EffectiveVolume.CurrentValue;
        }

        private void RefreshEffectiveVolume() => _effectiveVolume.Value = ComputeEffectiveVolume();

        private bool ComputeEffectivelyMuted() => _isMuted.CurrentValue || (ParentState != null && ParentState.IsEffectivelyMuted.CurrentValue);

        private void RefreshEffectivelyMuted() => _isEffectivelyMuted.Value = ComputeEffectivelyMuted();
    }
}
