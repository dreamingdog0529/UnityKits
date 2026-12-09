using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace UnityKits.Tween.Internal
{
    internal interface ITweenWaiterNode
    {
        ITweenWaiterNode? Next { get; set; }

        void NotifyCompleted();

        void NotifyCanceled();
    }

    internal sealed class TweenValueTaskSource : IValueTaskSource, ITweenWaiterNode
    {
        private const int StateCompleted = 1;
        private const int StateDetached = 2;
        private const int StateConsumed = 4;
        private const int StateReturned = 8;

        private static readonly Stack<TweenValueTaskSource> _pool = new Stack<TweenValueTaskSource>(32);
        private static readonly object _poolLock = new object();

        private ManualResetValueTaskSourceCore<bool> _core;
        private CancellationTokenRegistration _ctRegistration;
        private CancellationToken _cancellationToken;
        private TweenHandle _handle;
        private bool _cancelTweenOnToken;
        private int _state;

        public ITweenWaiterNode? Next { get; set; }

        public short Version => _core.Version;

        public static TweenValueTaskSource Rent(
            TweenHandle handle,
            bool cancelTweenOnToken,
            CancellationToken cancellationToken
        )
        {
            TweenValueTaskSource node;
            lock (_poolLock)
            {
                node = _pool.Count > 0 ? _pool.Pop() : new TweenValueTaskSource();
            }

            node._core.Reset();
            node._core.RunContinuationsAsynchronously = false;
            node._handle = handle;
            node._cancelTweenOnToken = cancelTweenOnToken;
            node._cancellationToken = cancellationToken;
            Volatile.Write(ref node._state, 0);
            node.Next = null;

            if (cancellationToken.CanBeCanceled)
            {
                node._ctRegistration = cancellationToken.Register(
                    static state => ((TweenValueTaskSource)state!).OnTokenCanceled(),
                    node,
                    useSynchronizationContext: false
                );
            }

            return node;
        }

        public static void ClearPool()
        {
            lock (_poolLock)
            {
                _pool.Clear();
            }
        }

        public void NotifyCompleted()
        {
            CompleteFromWaiterList(completed: true);
        }

        public void NotifyCanceled()
        {
            CompleteFromWaiterList(completed: false);
        }

        private void CompleteFromWaiterList(bool completed)
        {
            // NotifyWaiters unlinks Next before invoking this method, so mark Detached first.
            var prev = SetFlagAndGetPrevious(StateDetached);
            if ((prev & StateCompleted) != 0)
            {
                // Already completed by OnTokenCanceled; return to pool if consumer already called GetResult.
                if ((prev & StateConsumed) != 0)
                {
                    TryReturnToPool();
                }

                return;
            }

            if (!TrySetFlag(StateCompleted))
            {
                if ((Volatile.Read(ref _state) & StateConsumed) != 0)
                {
                    TryReturnToPool();
                }

                return;
            }

            _ctRegistration.Dispose();
            _ctRegistration = default;

            // Continuation may run synchronously and call GetResult -> ReturnToPool.
            // Do not touch any instance field after SetResult.
            _core.SetResult(completed);
        }

        private void OnTokenCanceled()
        {
            if (!TrySetFlag(StateCompleted))
            {
                return;
            }

            var handle = _handle;
            var shouldCancel = _cancelTweenOnToken;
            var ct = _cancellationToken;

            if (shouldCancel && handle.TryGetRunner(out var runner))
            {
                runner.CancelFromAnyThread(handle);
            }

            _core.SetException(new OperationCanceledException(ct));
        }

        public ValueTaskSourceStatus GetStatus(short token)
        {
            return _core.GetStatus(token);
        }

        public void OnCompleted(
            Action<object?> continuation,
            object? state,
            short token,
            ValueTaskSourceOnCompletedFlags flags
        )
        {
            _core.OnCompleted(continuation, state, token, flags);
        }

        public void GetResult(short token)
        {
            if (token != _core.Version)
            {
                // Let _core throw the standard InvalidOperationException without returning to pool.
                _core.GetResult(token);
                return;
            }

            if (!TrySetFlag(StateConsumed))
            {
                throw new InvalidOperationException("ValueTask result has already been consumed.");
            }

            try
            {
                _core.GetResult(token);
            }
            finally
            {
                if ((Volatile.Read(ref _state) & StateDetached) != 0)
                {
                    TryReturnToPool();
                }
            }
        }

        private bool TrySetFlag(int flag)
        {
            return (SetFlagAndGetPrevious(flag) & flag) == 0;
        }

        private int SetFlagAndGetPrevious(int flag)
        {
            while (true)
            {
                var current = Volatile.Read(ref _state);
                var updated = current | flag;
                if (Interlocked.CompareExchange(ref _state, updated, current) == current)
                {
                    return current;
                }
            }
        }

        private void TryReturnToPool()
        {
            if (!TrySetFlag(StateReturned))
            {
                return;
            }

            _handle = default;
            _cancelTweenOnToken = false;
            _cancellationToken = default;
            Next = null;
            _ctRegistration.Dispose();
            _ctRegistration = default;

            lock (_poolLock)
            {
                if (_pool.Count < 256)
                {
                    _pool.Push(this);
                }
            }
        }
    }
}
