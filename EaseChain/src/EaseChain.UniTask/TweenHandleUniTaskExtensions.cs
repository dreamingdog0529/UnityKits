using System.Threading;
using Cysharp.Threading.Tasks;

namespace EaseChain
{
    public static class TweenHandleUniTaskExtensions
    {
        public static UniTask ToUniTask(
            this TweenHandle handle,
            CancellationToken cancellationToken = default
        )
        {
            if (!handle.IsAlive)
            {
                return handle.Finish == TweenFinish.Completed
                    ? UniTask.CompletedTask
                    : UniTask.FromCanceled();
            }

            var state = new AwaitState(handle, new UniTaskCompletionSource());
            handle.OnComplete(state, s => s.Complete()).OnCancel(state, s => s.CancelFromTween());

            if (cancellationToken.IsCancellationRequested)
            {
                handle.Cancel();
                return UniTask.FromCanceled();
            }

            if (cancellationToken.CanBeCanceled)
            {
                state.Registration = cancellationToken.Register(
                    s => ((AwaitState)s).CancelTween(),
                    state
                );
            }

            return state.Source.Task;
        }

        private sealed class AwaitState
        {
            public readonly UniTaskCompletionSource Source;
            public CancellationTokenRegistration Registration;
            private readonly TweenHandle _handle;

            public AwaitState(TweenHandle handle, UniTaskCompletionSource source)
            {
                _handle = handle;
                Source = source;
            }

            public void Complete()
            {
                Registration.Dispose();
                Source.TrySetResult();
            }

            public void CancelFromTween()
            {
                Registration.Dispose();
                Source.TrySetCanceled();
            }

            public void CancelTween()
            {
                _handle.Cancel();
            }
        }
    }
}
