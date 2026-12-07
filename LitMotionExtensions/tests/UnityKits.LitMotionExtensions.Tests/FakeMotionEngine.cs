using System;
using System.Collections.Generic;

namespace UnityKits.LitMotionExtensions.Tests
{
    internal readonly struct FakeHandle : IEquatable<FakeHandle>
    {
        public readonly int Id;

        public FakeHandle(int id)
        {
            Id = id;
        }

        public bool Equals(FakeHandle other) => Id == other.Id;

        public override bool Equals(object? obj) => obj is FakeHandle other && Equals(other);

        public override int GetHashCode() => Id;

        public override string ToString() => $"FakeHandle({Id})";
    }

    internal sealed class FakeMotionState
    {
        public bool Active = true;
        public int CancelCount;
        public int CompleteCount;
        public Action? OnCancel;
        public Action? OnComplete;
    }

    internal sealed class FakeMotionEngine
    {
        private readonly Dictionary<int, FakeMotionState> _states = new();
        private int _nextId;

        public FakeHandle Start(Action? onCancel = null, Action? onComplete = null)
        {
            int id = ++_nextId;
            _states[id] = new FakeMotionState { OnCancel = onCancel, OnComplete = onComplete };
            return new FakeHandle(id);
        }

        public FakeMotionState GetState(FakeHandle handle) => _states[handle.Id];

        public bool IsActive(FakeHandle handle)
        {
            return handle.Id != 0 && _states.TryGetValue(handle.Id, out FakeMotionState? state) && state.Active;
        }

        public void MarkFinished(FakeHandle handle)
        {
            if (_states.TryGetValue(handle.Id, out FakeMotionState? state))
            {
                state.Active = false;
            }
        }

        public void Cancel(FakeHandle handle)
        {
            if (!_states.TryGetValue(handle.Id, out FakeMotionState? state) || !state.Active)
            {
                return;
            }

            state.Active = false;
            state.CancelCount++;
            state.OnCancel?.Invoke();
        }

        public void Complete(FakeHandle handle)
        {
            if (!_states.TryGetValue(handle.Id, out FakeMotionState? state) || !state.Active)
            {
                return;
            }

            state.Active = false;
            state.CompleteCount++;
            state.OnComplete?.Invoke();
        }
    }

    internal readonly struct FakeHandleAdapter : IMotionHandleAdapter<FakeHandle>
    {
        private readonly FakeMotionEngine _engine;

        public FakeHandleAdapter(FakeMotionEngine engine)
        {
            _engine = engine;
        }

        public bool IsActive(FakeHandle handle) => _engine.IsActive(handle);

        public void Cancel(FakeHandle handle) => _engine.Cancel(handle);

        public void Complete(FakeHandle handle) => _engine.Complete(handle);
    }
}
