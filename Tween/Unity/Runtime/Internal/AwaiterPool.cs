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
        private static readonly Stack<TweenValueTaskSource> _pool = new Stack<TweenValueTaskSource>(32);
        private static readonly object _poolLock = new object();

        private ManualResetValueTaskSourceCore<bool> _core;
        private CancellationTokenRegistration _ctRegistration;
        private TweenHandle _handle;
        private bool _cancelTweenOnToken;
        private bool _completed;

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
            node._completed = false;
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
            if (_completed)
            {
                return;
            }

            _completed = true;
            _ctRegistration.Dispose();
            _ctRegistration = default;
            _core.SetResult(true);
        }

        public void NotifyCanceled()
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _ctRegistration.Dispose();
            _ctRegistration = default;
            _core.SetResult(false);
        }

        private void OnTokenCanceled()
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            var handle = _handle;
            var shouldCancel = _cancelTweenOnToken;
            _ctRegistration.Dispose();
            _ctRegistration = default;

            if (shouldCancel)
            {
                handle.Cancel();
            }

            _core.SetException(new OperationCanceledException());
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
            try
            {
                _core.GetResult(token);
            }
            finally
            {
                ReturnToPool();
            }
        }

        private void ReturnToPool()
        {
            _handle = default;
            _cancelTweenOnToken = false;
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
