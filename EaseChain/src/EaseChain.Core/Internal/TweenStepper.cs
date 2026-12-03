namespace UnityKits.EaseChain.Internal
{
    internal sealed class TweenStepper<TValue, TInterpolator, TState>
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        private readonly SlotStore<TValue, TInterpolator, TState> _store;
        private readonly TweenPool<TValue, TInterpolator, TState> _pool;

        public TweenStepper(SlotStore<TValue, TInterpolator, TState> store, TweenPool<TValue, TInterpolator, TState> pool)
        {
            _store = store;
            _pool = pool;
        }

        public void Step(int index, float dt)
        {
            float remaining = dt;
            {
                ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[index];
                if (slot.DelayRemaining > 0f)
                {
                    if (remaining <= slot.DelayRemaining)
                    {
                        slot.DelayRemaining -= remaining;
                        return;
                    }
                    remaining -= slot.DelayRemaining;
                    slot.DelayRemaining = 0f;
                }
                if (slot.Duration == 0f)
                {
                    Complete(index);
                    return;
                }
                if (remaining == 0f)
                {
                    return;
                }
                slot.Elapsed += remaining;
            }

            bool finishing = false;
            TValue value;
            {
                ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[index];
                while (slot.Elapsed >= slot.Duration)
                {
                    if (slot.LoopsTotal != -1 && slot.IterationIndex + 1 >= slot.LoopsTotal)
                    {
                        finishing = true;
                        slot.Elapsed = slot.Duration;
                        break;
                    }
                    slot.Elapsed -= slot.Duration;
                    slot.IterationIndex++;
                }
                float rawT = slot.Elapsed / slot.Duration;
                value = ComputeValue(in slot, slot.IterationIndex, rawT);
            }

            _pool.InvokeUpdate(index, value);

            if (!_store.Slots[index].Active)
            {
                return;
            }
            if (_store.Slots[index].PendingFinish != TweenFinish.None)
            {
                Drain(index);
                return;
            }
            if (finishing)
            {
                _pool.PerformFinish(index, TweenFinish.Completed);
            }
        }

        public void Complete(int index)
        {
            if (!_store.Slots[index].Active)
            {
                return;
            }
            TValue endValue = ComputeValue(in _store.Slots[index], _store.Slots[index].IterationIndex, 1f);
            _pool.InvokeUpdate(index, endValue);
            if (!_store.Slots[index].Active)
            {
                return;
            }
            if (_store.Slots[index].PendingFinish != TweenFinish.None)
            {
                Drain(index);
                return;
            }
            _pool.PerformFinish(index, TweenFinish.Completed);
        }

        public void Drain(int index)
        {
            while (_store.Slots[index].Active && _store.Slots[index].PendingFinish != TweenFinish.None)
            {
                TweenFinish reason = _store.Slots[index].PendingFinish;
                _store.Slots[index].PendingFinish = TweenFinish.None;
                if (reason == TweenFinish.Cancelled)
                {
                    _pool.PerformFinish(index, TweenFinish.Cancelled);
                }
                else
                {
                    TValue endValue = ComputeValue(in _store.Slots[index], _store.Slots[index].IterationIndex, 1f);
                    _pool.InvokeUpdate(index, endValue);
                    if (!_store.Slots[index].Active)
                    {
                        break;
                    }
                    if (_store.Slots[index].PendingFinish == TweenFinish.None)
                    {
                        _pool.PerformFinish(index, TweenFinish.Completed);
                    }
                }
            }
        }

        private static TValue ComputeValue(in TweenSlot<TValue, TInterpolator, TState> slot, int iteration, float rawT)
        {
            bool mirrored = slot.LoopMode == LoopMode.PingPong && (iteration & 1) == 1;
            float eased = mirrored ? EvaluateEase(in slot, 1f - rawT) : EvaluateEase(in slot, rawT);
            if (!slot.Relative)
            {
                return slot.Interpolator.Lerp(slot.From, slot.To, eased);
            }
            if (slot.LoopMode == LoopMode.Restart)
            {
                float k = iteration + eased;
                return slot.Interpolator.Add(slot.From, slot.Interpolator.Lerp(slot.Interpolator.Zero, slot.To, k));
            }
            return slot.Interpolator.Add(slot.From, slot.Interpolator.Lerp(slot.Interpolator.Zero, slot.To, eased));
        }

        private static float EvaluateEase(in TweenSlot<TValue, TInterpolator, TState> slot, float t)
        {
            return slot.CustomEase != null ? slot.CustomEase(t) : Easing.Evaluate(slot.Ease, t);
        }
    }
}
