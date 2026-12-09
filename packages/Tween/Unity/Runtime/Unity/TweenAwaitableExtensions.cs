using System;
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

            // UnityEngine.Awaitable does not notify AwaitableCompletionSource when the consumer
            // finishes GetResult(), so AwaitableCompletionSource cannot be safely Reset() and pooled
            // without risking corruption. For zero-allocation awaiting, use ToValueTask().
            var node = new TweenAwaitableNode(handle, cancelTweenOnToken, cancellationToken);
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
        private int _finished;

        public ITweenWaiterNode? Next { get; set; }

        public Awaitable Awaitable => _source.Awaitable;

        public TweenAwaitableNode(TweenHandle handle, bool cancelTweenOnToken, CancellationToken cancellationToken)
        {
            _handle = handle;
            _cancelTweenOnToken = cancelTweenOnToken;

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
            if (Interlocked.Exchange(ref _finished, 1) != 0)
            {
                return;
            }

            CleanupRegistration();
            _source.TrySetResult();
        }

        public void NotifyCanceled()
        {
            if (Interlocked.Exchange(ref _finished, 1) != 0)
            {
                return;
            }

            CleanupRegistration();
            _source.TrySetResult();
        }

        private void OnTokenCanceled()
        {
            if (Interlocked.Exchange(ref _finished, 1) != 0)
            {
                return;
            }

            var handle = _handle;
            var shouldCancel = _cancelTweenOnToken;
            CleanupRegistration();

            if (shouldCancel && handle.TryGetRunner(out var runner))
            {
                runner.CancelFromAnyThread(handle);
            }

            _source.TrySetCanceled();
        }

        private void CleanupRegistration()
        {
            _handle = default;
            _cancelTweenOnToken = false;
            _ctRegistration.Dispose();
            _ctRegistration = default;
        }
    }
}
