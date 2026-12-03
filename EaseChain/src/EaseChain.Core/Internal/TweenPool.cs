using System;
using System.Collections.Generic;

namespace UnityKits.EaseChain.Internal
{
    internal sealed class TweenPool<TValue, TInterpolator, TState> : IPool, IPoolOps
        where TInterpolator : struct, ITweenInterpolator<TValue>
    {
        private readonly SlotStore<TValue, TInterpolator, TState> _store = new SlotStore<TValue, TInterpolator, TState>();
        private readonly TweenStepper<TValue, TInterpolator, TState> _stepper;
        private int _activeCount;

        public TweenPool()
        {
            _stepper = new TweenStepper<TValue, TInterpolator, TState>(_store, this);
        }

        public int PoolId { get; set; }

        public int ActiveCount => _activeCount;

        public TweenHandle Start(in TweenConfig<TValue, TInterpolator> config, TState state, TweenUpdateCallback<TValue, TState> onUpdate)
        {
            int index = _store.Allocate();
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[index];
            slot.Active = true;
            slot.LastFinishedHandle = null;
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
            slot.LoopMode = config.LoopMode;
            slot.Relative = config.Relative;
            slot.Unscaled = config.Unscaled;
            slot.Ease = config.Ease;
            slot.CustomEase = config.CustomEase;
            slot.ReplacesPrevious = config.ReplacesPrevious;
            slot.ReplacementTarget = config.ReplacementTarget;
            slot.ReplacementProperty = config.ReplacementProperty;
            slot.State = state;
            slot.OnUpdate = onUpdate;
            slot.CompleteCallbacks = null;
            slot.CancelCallbacks = null;
            var handle = new TweenHandle(this, index);
            slot.Handle = handle;
            _activeCount++;
            return handle;
        }

        public bool IsAlive(TweenHandle handle)
        {
            int slotId = handle.SlotId;
            return slotId >= 0 && slotId < _store.Capacity && _store.Slots[slotId].Active && ReferenceEquals(_store.Slots[slotId].Handle, handle);
        }

        public bool HasPendingFinish(TweenHandle handle)
        {
            return IsAlive(handle) && _store.Slots[handle.SlotId].PendingFinish != TweenFinish.None;
        }

        public float GetProgress(TweenHandle handle)
        {
            int slotId = handle.SlotId;
            if (slotId < 0 || slotId >= _store.Capacity)
            {
                return 0f;
            }
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[slotId];
            if (slot.Active && ReferenceEquals(slot.Handle, handle))
            {
                if (slot.DelayRemaining > 0f || slot.Duration == 0f)
                {
                    return 0f;
                }
                float progress = slot.Elapsed / slot.Duration;
                return progress > 1f ? 1f : progress;
            }
            return ReferenceEquals(slot.LastFinishedHandle, handle) ? slot.LastFinishProgress : 0f;
        }

        public TweenFinish GetFinish(TweenHandle handle)
        {
            int slotId = handle.SlotId;
            if (slotId < 0 || slotId >= _store.Capacity)
            {
                return TweenFinish.None;
            }
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[slotId];
            if (slot.Active && ReferenceEquals(slot.Handle, handle))
            {
                return TweenFinish.None;
            }
            return ReferenceEquals(slot.LastFinishedHandle, handle) ? slot.LastFinish : TweenFinish.None;
        }

        public void Cancel(TweenHandle handle)
        {
            if (!IsAlive(handle))
            {
                return;
            }
            if (TweenEngine.CallbackDepth > 0)
            {
                _store.Slots[handle.SlotId].PendingFinish = TweenFinish.Cancelled;
                return;
            }
            PerformFinish(handle.SlotId, TweenFinish.Cancelled);
            TweenEngine.DrainAllPending();
        }

        public void Complete(TweenHandle handle)
        {
            if (!IsAlive(handle))
            {
                return;
            }
            if (TweenEngine.CallbackDepth > 0)
            {
                _store.Slots[handle.SlotId].PendingFinish = TweenFinish.Completed;
                return;
            }
            _stepper.Complete(handle.SlotId);
            TweenEngine.DrainAllPending();
        }

        public void Abandon(TweenHandle handle)
        {
            if (!IsAlive(handle))
            {
                return;
            }
            int slotId = handle.SlotId;
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[slotId];
            slot.Active = false;
            slot.Handle = null;
            slot.PendingFinish = TweenFinish.None;
            slot.CompleteCallbacks = null;
            slot.CancelCallbacks = null;
            slot.OnUpdate = null;
            slot.State = default!;
            _activeCount--;
            _store.Free(slotId);
        }

        public void AddCompleteCallback(TweenHandle handle, Delegate callback, object? state, Action<Delegate, object?> invoker)
        {
            if (!IsAlive(handle))
            {
                return;
            }
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[handle.SlotId];
            if (slot.CompleteCallbacks == null)
            {
                slot.CompleteCallbacks = new List<TweenCallbackEntry>();
            }
            slot.CompleteCallbacks.Add(
                new TweenCallbackEntry
                {
                    Callback = callback,
                    State = state,
                    Invoker = invoker,
                }
            );
        }

        public void AddCancelCallback(TweenHandle handle, Delegate callback, object? state, Action<Delegate, object?> invoker)
        {
            if (!IsAlive(handle))
            {
                return;
            }
            ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[handle.SlotId];
            if (slot.CancelCallbacks == null)
            {
                slot.CancelCallbacks = new List<TweenCallbackEntry>();
            }
            slot.CancelCallbacks.Add(
                new TweenCallbackEntry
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
            for (int i = 0; i < _store.Capacity; i++)
            {
                ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[i];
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
                    _stepper.Drain(i);
                    continue;
                }
                _stepper.Step(i, deltaTime);
            }
        }

        public void EndPass()
        {
            _store.EndPass();
        }

        public bool DrainPending()
        {
            bool drained = false;
            for (int i = 0; i < _store.Capacity; i++)
            {
                if (_store.Slots[i].Active && _store.Slots[i].PendingFinish != TweenFinish.None)
                {
                    _stepper.Drain(i);
                    drained = true;
                }
            }
            return drained;
        }

        public void CollectLive(List<TweenHandle> into)
        {
            for (int i = 0; i < _store.NextUnused; i++)
            {
                if (_store.Slots[i].Active)
                {
                    into.Add(_store.Slots[i].Handle!);
                }
            }
        }

        internal void PerformFinish(int index, TweenFinish reason)
        {
            List<TweenCallbackEntry>? callbacks;
            TweenHandle handle;
            float progress;
            bool hasReplacementKey;
            object? conflictTarget;
            int conflictProperty;
            {
                ref TweenSlot<TValue, TInterpolator, TState> slot = ref _store.Slots[index];
                if (!slot.Active)
                {
                    return;
                }
                progress = reason == TweenFinish.Completed ? 1f : (slot.DelayRemaining > 0f || slot.Duration == 0f ? 0f : Math.Min(1f, slot.Elapsed / slot.Duration));
                handle = slot.Handle!;
                callbacks = reason == TweenFinish.Completed ? slot.CompleteCallbacks : slot.CancelCallbacks;
                hasReplacementKey = slot.ReplacesPrevious;
                conflictTarget = slot.ReplacementTarget;
                conflictProperty = slot.ReplacementProperty;

                slot.LastFinish = reason;
                slot.LastFinishProgress = progress;
                slot.LastFinishedHandle = handle;
                slot.Active = false;
                slot.Handle = null;
                slot.PendingFinish = TweenFinish.None;
                slot.CompleteCallbacks = null;
                slot.CancelCallbacks = null;
                slot.OnUpdate = null;
                slot.State = default!;
                _activeCount--;
            }

            _store.Free(index);

            if (hasReplacementKey)
            {
                ReplacementRegistry.Release(handle, conflictTarget, conflictProperty);
            }

            TweenEngine.RaiseFinished(new TweenFinishInfo(handle, reason, progress));

            if (callbacks != null)
            {
                for (int i = 0; i < callbacks.Count; i++)
                {
                    TweenCallbackEntry entry = callbacks[i];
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

        internal void InvokeUpdate(int index, TValue value)
        {
            TweenUpdateCallback<TValue, TState>? callback = _store.Slots[index].OnUpdate;
            if (callback == null)
            {
                return;
            }
            TState state = _store.Slots[index].State;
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
    }
}
