using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Foundation.Channels
{
    // 自分の量と遮断の状態を持ち、親の実効値を購読して実効値を再計算する状態の骨格。
    // 実効の量は祖先の量の積で、遮断が立った段から下は量が 0 になる。実効の遮断は親子の論理和である
    public abstract class ChannelStateBase : IDisposable
    {
        private readonly List<IDisposable> _subscriptions = new();
        private readonly ReactiveProperty<float> _amount = new(1f);
        private readonly ReactiveProperty<bool> _isBlocked = new(false);
        private readonly ReactiveProperty<float> _effectiveAmount;
        private readonly ReactiveProperty<bool> _isEffectivelyBlocked;

        protected ChannelStateBase(ChannelStateBase parentState)
        {
            ParentState = parentState;

            _effectiveAmount = new ReactiveProperty<float>(ComputeEffectiveAmount());
            _isEffectivelyBlocked = new ReactiveProperty<bool>(ComputeEffectivelyBlocked());
            _subscriptions.Add(_amount.Subscribe(_ => RefreshEffectiveAmount()));
            _subscriptions.Add(_isBlocked.Subscribe(_ => RefreshEffectiveAmount()));
            _subscriptions.Add(_isBlocked.Subscribe(_ => RefreshEffectivelyBlocked()));
            if (parentState != null)
            {
                _subscriptions.Add(parentState.EffectiveAmount.Subscribe(_ => RefreshEffectiveAmount()));
                _subscriptions.Add(parentState.IsEffectivelyBlocked.Subscribe(_ => RefreshEffectivelyBlocked()));
            }
        }

        public ChannelStateBase ParentState { get; }

        public ReadOnlyReactiveProperty<float> Amount => _amount;

        public ReadOnlyReactiveProperty<float> EffectiveAmount => _effectiveAmount;

        public ReadOnlyReactiveProperty<bool> IsBlocked => _isBlocked;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyBlocked => _isEffectivelyBlocked;

        public void SetAmount(float amount) => _amount.Value = ValidateAmount(amount);

        public void SetBlocked(bool blocked) => _isBlocked.Value = blocked;

        public virtual void Dispose()
        {
            foreach (var subscription in _subscriptions)
                subscription.Dispose();
            _amount.Dispose();
            _isBlocked.Dispose();
            _effectiveAmount.Dispose();
            _isEffectivelyBlocked.Dispose();
        }

        // 保持する量の検証と丸めはドメイン側が決める
        protected abstract float ValidateAmount(float amount);

        private float ComputeEffectiveAmount()
        {
            var own = _isBlocked.CurrentValue ? 0f : _amount.CurrentValue;
            return ParentState == null ? own : own * ParentState.EffectiveAmount.CurrentValue;
        }

        private void RefreshEffectiveAmount() => _effectiveAmount.Value = ComputeEffectiveAmount();

        private bool ComputeEffectivelyBlocked() => _isBlocked.CurrentValue || (ParentState != null && ParentState.IsEffectivelyBlocked.CurrentValue);

        private void RefreshEffectivelyBlocked() => _isEffectivelyBlocked.Value = ComputeEffectivelyBlocked();
    }
}
