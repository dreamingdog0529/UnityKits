using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public static class TweenAwaitableExtensions
    {
        public static Awaitable ToAwaitable(this TweenHandle handle, CancellationToken cancellationToken = default) =>
            ToAwaitable(handle, cancelTweenOnToken: true, cancellationToken);

        public static Awaitable ToAwaitable(
            this TweenHandle handle,
            bool cancelTweenOnToken,
            CancellationToken cancellationToken = default
        )
        {
            if (cancellationToken.IsCancellationRequested)
            {
                if (cancelTweenOnToken)
                {
                    handle.Cancel();
                }

                return CreateCanceledAwaitable();
            }

            if (!handle.TryGetRunner(out var runner) || !runner.IsActive(handle))
            {
                return CreateCompletedAwaitable();
            }

            var node = TweenAwaitablePool.Rent(handle, cancelTweenOnToken, cancellationToken);
            if (!runner.AttachWaiter(handle, node))
            {
                node.NotifyCompleted();
            }

            return node.Awaitable;
        }

        private static Awaitable CreateCompletedAwaitable()
        {
            var source = new AwaitableCompletionSource();
            source.SetResult();
            return source.Awaitable;
        }

        private static Awaitable CreateCanceledAwaitable()
        {
            var source = new AwaitableCompletionSource();
            source.SetCanceled();
            return source.Awaitable;
        }
    }

    internal sealed class TweenAwaitableNode : ITweenWaiterNode
    {
        private readonly AwaitableCompletionSource _source = new AwaitableCompletionSource();
        private CancellationTokenRegistration _ctRegistration;
        private TweenHandle _handle;
        private bool _cancelTweenOnToken;
        private bool _finished;

        public ITweenWaiterNode? Next { get; set; }

        public Awaitable Awaitable => _source.Awaitable;

        public void Initialize(TweenHandle handle, bool cancelTweenOnToken, CancellationToken cancellationToken)
        {
            _source.Reset();
            _handle = handle;
            _cancelTweenOnToken = cancelTweenOnToken;
            _finished = false;
            Next = null;

            if (cancellationToken.CanBeCanceled)
            {
                _ctRegistration = cancellationToken.Register(
                    static state => ((TweenAwaitableNode)state!).OnTokenCanceled(),
                    this,
                    useSynchronizationContext: false
                );
            }
        }

        public void NotifyCompleted()
        {
            if (_finished)
            {
                return;
            }

            _finished = true;
            _ctRegistration.Dispose();
            _ctRegistration = default;
            _source.TrySetResult();
        }

        public void NotifyCanceled()
        {
            if (_finished)
            {
                return;
            }

            _finished = true;
            _ctRegistration.Dispose();
            _ctRegistration = default;
            _source.TrySetResult();
        }

        private void OnTokenCanceled()
        {
            if (_finished)
            {
                return;
            }

            _finished = true;
            var handle = _handle;
            var shouldCancel = _cancelTweenOnToken;
            _ctRegistration.Dispose();
            _ctRegistration = default;

            if (shouldCancel)
            {
                handle.Cancel();
            }

            _source.TrySetCanceled();
        }
    }

    internal static class TweenAwaitablePool
    {
        private static readonly Stack<TweenAwaitableNode> _pool = new Stack<TweenAwaitableNode>(16);
        private static readonly object _lock = new object();

        public static TweenAwaitableNode Rent(
            TweenHandle handle,
            bool cancelTweenOnToken,
            CancellationToken cancellationToken
        )
        {
            TweenAwaitableNode node;
            lock (_lock)
            {
                node = _pool.Count > 0 ? _pool.Pop() : new TweenAwaitableNode();
            }

            node.Initialize(handle, cancelTweenOnToken, cancellationToken);
            return node;
        }

        public static void ClearPool()
        {
            lock (_lock)
            {
                _pool.Clear();
            }
        }
    }
}
