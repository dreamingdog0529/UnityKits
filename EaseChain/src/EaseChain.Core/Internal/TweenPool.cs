using System;
using System.Collections.Generic;

namespace EaseChain.Internal
{
    internal sealed class TweenPool<TValue, TInterpolator, TState> : IPool, IPoolOps
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        private struct CallbackEntry
        {
            public Delegate Callback;
            public object State;
            public Action<Delegate, object> Invoker;
        }

        private struct Slot
        {
            public bool Active;
            public int Generation;
            public int LastFinishGeneration;
            public TweenFinish LastFinish;
            public float LastFinishProgress;
            public TweenFinish PendingFinish;
            public int BirthPass;

            public TValue From;
            public TValue To;
            public TInterpolator Interpolator;
            public float Duration;
            public float DelayRemaining;
            public float Elapsed;
            public int LoopsTotal;
            public int IterationIndex;
            public LoopType LoopType;
            public bool Relative;
            public bool Unscaled;
            public Ease Ease;
            public Func<float, float> CustomEase;
            public bool HasConflictKey;
            public object ConflictTarget;
            public int ConflictProperty;

            public TState State;
            public TweenUpdateCallback<TValue, TState> OnUpdate;
            public List<CallbackEntry> CompleteCallbacks;
            public List<CallbackEntry> CancelCallbacks;
        }

        private Slot[] _slots = new Slot[16];
        private int _nextUnused;
        private readonly Stack<int> _free = new Stack<int>();
        private readonly List<int> _deferredFree = new List<int>();
        private int _activeCount;

        public int PoolId { get; set; }

        public int ActiveCount => _activeCount;

        public TweenHandle Start(
            in TweenConfig<TValue, TInterpolator> config,
            TState state,
            TweenUpdateCallback<TValue, TState> onUpdate
        )
        {
            int index = AllocateSlot();
            ref Slot slot = ref _slots[index];
            slot.Active = true;
            if (slot.Generation == 0)
            {
                slot.Generation = 1;
            }
            slot.LastFinishGeneration = 0;
            slot.LastFinish = TweenFinish.None;
            slot.PendingFinish = TweenFinish.None;
            slot.BirthPass = TweenEngine.CurrentPass;
            slot.From = config.From;
            slot.To = config.To;
            slot.Interpolator = new TInterpolator();
            slot.Duration = config.Duration;
            slot.DelayRemaining = config.Delay;
            slot.Elapsed = 0f;
            slot.LoopsTotal = config.Loops;
            slot.IterationIndex = 0;
            slot.LoopType = config.LoopType;
            slot.Relative = config.Relative;
            slot.Unscaled = config.Unscaled;
            slot.Ease = config.Ease;
            slot.CustomEase = config.CustomEase;
            slot.HasConflictKey = config.HasConflictKey;
            slot.ConflictTarget = config.ConflictTarget;
            slot.ConflictProperty = config.ConflictProperty;
            slot.State = state;
            slot.OnUpdate = onUpdate;
            slot.CompleteCallbacks = null;
            slot.CancelCallbacks = null;
            _activeCount++;
            return new TweenHandle(PoolId, index, slot.Generation);
        }

        private int AllocateSlot()
        {
            if (_free.Count > 0)
            {
                return _free.Pop();
            }
            if (_nextUnused >= _slots.Length)
            {
                Array.Resize(ref _slots, _slots.Length * 2);
            }
            return _nextUnused++;
        }

        public bool IsAlive(int slotId, int generation)
        {
            return slotId >= 0
                && slotId < _slots.Length
                && _slots[slotId].Active
                && _slots[slotId].Generation == generation;
        }

        public bool HasPendingFinish(int slotId, int generation)
        {
            return IsAlive(slotId, generation) && _slots[slotId].PendingFinish != TweenFinish.None;
        }

        public float GetProgress(int slotId, int generation)
        {
            if (slotId < 0 || slotId >= _slots.Length)
            {
                return 0f;
            }
            ref Slot slot = ref _slots[slotId];
            if (slot.Active && slot.Generation == generation)
            {
                if (slot.DelayRemaining > 0f || slot.Duration == 0f)
                {
                    return 0f;
                }
                float progress = slot.Elapsed / slot.Duration;
                return progress > 1f ? 1f : progress;
            }
            return slot.LastFinishGeneration == generation ? slot.LastFinishProgress : 0f;
        }

        public TweenFinish GetFinish(int slotId, int generation)
        {
            if (slotId < 0 || slotId >= _slots.Length)
            {
                return TweenFinish.None;
            }
            ref Slot slot = ref _slots[slotId];
            if (slot.Active && slot.Generation == generation)
            {
                return TweenFinish.None;
            }
            return slot.LastFinishGeneration == generation ? slot.LastFinish : TweenFinish.None;
        }

        public void Cancel(int slotId, int generation)
        {
            if (!IsAlive(slotId, generation))
            {
                return;
            }
            if (TweenEngine.CallbackDepth > 0)
            {
                _slots[slotId].PendingFinish = TweenFinish.Cancelled;
                return;
            }
            PerformFinish(slotId, TweenFinish.Cancelled);
            TweenEngine.DrainAllPending();
        }

        public void Complete(int slotId, int generation)
        {
            if (!IsAlive(slotId, generation))
            {
                return;
            }
            if (TweenEngine.CallbackDepth > 0)
            {
                _slots[slotId].PendingFinish = TweenFinish.Completed;
                return;
            }
            DoComplete(slotId);
            TweenEngine.DrainAllPending();
        }

        public void Abandon(int slotId, int generation)
        {
            if (!IsAlive(slotId, generation))
            {
                return;
            }
            ref Slot slot = ref _slots[slotId];
            slot.Generation += 1;
            slot.Active = false;
            slot.PendingFinish = TweenFinish.None;
            slot.CompleteCallbacks = null;
            slot.CancelCallbacks = null;
            slot.OnUpdate = null;
            slot.State = default;
            _activeCount--;
            if (TweenEngine.InPass)
            {
                _deferredFree.Add(slotId);
            }
            else
            {
                _free.Push(slotId);
            }
        }

        public void AddCompleteCallback(
            int slotId,
            int generation,
            Delegate callback,
            object state,
            Action<Delegate, object> invoker
        )
        {
            if (!IsAlive(slotId, generation))
            {
                return;
            }
            ref Slot slot = ref _slots[slotId];
            if (slot.CompleteCallbacks == null)
            {
                slot.CompleteCallbacks = new List<CallbackEntry>();
            }
            slot.CompleteCallbacks.Add(
                new CallbackEntry
                {
                    Callback = callback,
                    State = state,
                    Invoker = invoker,
                }
            );
        }

        public void AddCancelCallback(
            int slotId,
            int generation,
            Delegate callback,
            object state,
            Action<Delegate, object> invoker
        )
        {
            if (!IsAlive(slotId, generation))
            {
                return;
            }
            ref Slot slot = ref _slots[slotId];
            if (slot.CancelCallbacks == null)
            {
                slot.CancelCallbacks = new List<CallbackEntry>();
            }
            slot.CancelCallbacks.Add(
                new CallbackEntry
                {
                    Callback = callback,
                    State = state,
                    Invoker = invoker,
                }
            );
        }

        public void Update(float deltaTime, bool unscaledChannel)
        {
            int pass = TweenEngine.CurrentPass;
            for (int i = 0; i < _slots.Length; i++)
            {
                ref Slot slot = ref _slots[i];
                if (!slot.Active || slot.Unscaled != unscaledChannel)
                {
                    continue;
                }
                if (slot.BirthPass == pass)
                {
                    continue;
                }
                if (slot.PendingFinish != TweenFinish.None)
                {
                    DrainSlot(i);
                    continue;
                }
                StepSlot(i, deltaTime);
            }
        }

        public void EndPass()
        {
            for (int i = 0; i < _deferredFree.Count; i++)
            {
                _free.Push(_deferredFree[i]);
            }
            _deferredFree.Clear();
        }

        public bool DrainPending()
        {
            bool drained = false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].PendingFinish != TweenFinish.None)
                {
                    DrainSlot(i);
                    drained = true;
                }
            }
            return drained;
        }

        public void CollectLive(List<TweenHandle> into)
        {
            for (int i = 0; i < _nextUnused; i++)
            {
                if (_slots[i].Active)
                {
                    into.Add(new TweenHandle(PoolId, i, _slots[i].Generation));
                }
            }
        }

        private void StepSlot(int index, float dt)
        {
            float remaining = dt;
            {
                ref Slot slot = ref _slots[index];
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
                    DoComplete(index);
                    return;
                }
                slot.Elapsed += remaining;
            }

            bool finishing = false;
            TValue value;
            {
                ref Slot slot = ref _slots[index];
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

            InvokeUpdate(index, value);

            if (!_slots[index].Active)
            {
                return;
            }
            if (_slots[index].PendingFinish != TweenFinish.None)
            {
                DrainSlot(index);
                return;
            }
            if (finishing)
            {
                PerformFinish(index, TweenFinish.Completed);
            }
        }

        private void DoComplete(int index)
        {
            if (!_slots[index].Active)
            {
                return;
            }
            TValue endValue = ComputeValue(in _slots[index], _slots[index].IterationIndex, 1f);
            InvokeUpdate(index, endValue);
            if (!_slots[index].Active)
            {
                return;
            }
            if (_slots[index].PendingFinish != TweenFinish.None)
            {
                DrainSlot(index);
                return;
            }
            PerformFinish(index, TweenFinish.Completed);
        }

        private void DrainSlot(int index)
        {
            while (_slots[index].Active && _slots[index].PendingFinish != TweenFinish.None)
            {
                TweenFinish reason = _slots[index].PendingFinish;
                _slots[index].PendingFinish = TweenFinish.None;
                if (reason == TweenFinish.Cancelled)
                {
                    PerformFinish(index, TweenFinish.Cancelled);
                }
                else
                {
                    TValue endValue = ComputeValue(
                        in _slots[index],
                        _slots[index].IterationIndex,
                        1f
                    );
                    InvokeUpdate(index, endValue);
                    if (!_slots[index].Active)
                    {
                        break;
                    }
                    if (_slots[index].PendingFinish == TweenFinish.None)
                    {
                        PerformFinish(index, TweenFinish.Completed);
                    }
                }
            }
        }

        private void PerformFinish(int index, TweenFinish reason)
        {
            List<CallbackEntry> callbacks;
            TweenHandle handle;
            float progress;
            bool hasConflictKey;
            object conflictTarget;
            int conflictProperty;
            {
                ref Slot slot = ref _slots[index];
                if (!slot.Active)
                {
                    return;
                }
                progress =
                    reason == TweenFinish.Completed
                        ? 1f
                        : (
                            slot.DelayRemaining > 0f || slot.Duration == 0f
                                ? 0f
                                : Math.Min(1f, slot.Elapsed / slot.Duration)
                        );
                handle = new TweenHandle(PoolId, index, slot.Generation);
                callbacks =
                    reason == TweenFinish.Completed ? slot.CompleteCallbacks : slot.CancelCallbacks;
                hasConflictKey = slot.HasConflictKey;
                conflictTarget = slot.ConflictTarget;
                conflictProperty = slot.ConflictProperty;

                slot.LastFinish = reason;
                slot.LastFinishProgress = progress;
                slot.LastFinishGeneration = slot.Generation;
                slot.Generation += 1;
                slot.Active = false;
                slot.PendingFinish = TweenFinish.None;
                slot.CompleteCallbacks = null;
                slot.CancelCallbacks = null;
                slot.OnUpdate = null;
                slot.State = default;
                _activeCount--;
            }

            if (TweenEngine.InPass)
            {
                _deferredFree.Add(index);
            }
            else
            {
                _free.Push(index);
            }

            if (hasConflictKey)
            {
                ConflictRegistry.Release(handle, conflictTarget, conflictProperty);
            }

            TweenEngine.RaiseFinished(new TweenFinishInfo(handle, reason, progress));

            if (callbacks != null)
            {
                for (int i = 0; i < callbacks.Count; i++)
                {
                    CallbackEntry entry = callbacks[i];
                    TweenEngine.EnterCallback();
                    try
                    {
                        entry.Invoker(entry.Callback, entry.State);
                    }
                    finally
                    {
                        TweenEngine.ExitCallback();
                    }
                }
            }
        }

        private void InvokeUpdate(int index, TValue value)
        {
            TweenUpdateCallback<TValue, TState> callback = _slots[index].OnUpdate;
            if (callback == null)
            {
                return;
            }
            TState state = _slots[index].State;
            TweenEngine.EnterCallback();
            try
            {
                callback(value, state);
            }
            finally
            {
                TweenEngine.ExitCallback();
            }
        }

        private static TValue ComputeValue(in Slot slot, int iteration, float rawT)
        {
            bool mirrored = slot.LoopType == LoopType.Yoyo && (iteration & 1) == 1;
            float eased = mirrored ? EvaluateEase(in slot, 1f - rawT) : EvaluateEase(in slot, rawT);
            if (!slot.Relative)
            {
                return slot.Interpolator.Lerp(slot.From, slot.To, eased);
            }
            if (slot.LoopType == LoopType.Restart)
            {
                float k = iteration + eased;
                return slot.Interpolator.Add(
                    slot.From,
                    slot.Interpolator.Lerp(slot.Interpolator.Zero, slot.To, k)
                );
            }
            return slot.Interpolator.Add(
                slot.From,
                slot.Interpolator.Lerp(slot.Interpolator.Zero, slot.To, eased)
            );
        }

        private static float EvaluateEase(in Slot slot, float t)
        {
            return slot.CustomEase != null ? slot.CustomEase(t) : Easing.Evaluate(slot.Ease, t);
        }
    }
}
