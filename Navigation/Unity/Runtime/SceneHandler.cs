using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    public abstract class SceneHandler
    {
        public virtual UniTask OnEnterAsync(SceneEnterContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask OnExitAsync(SceneExitContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) => UniTask.FromResult(BackHandling.Propagate);

        internal virtual object? CaptureStateInternal() => null;
    }

    public abstract class SceneHandler<TState> : SceneHandler
        where TState : class
    {
        public sealed override UniTask OnEnterAsync(SceneEnterContext context, CancellationToken cancellationToken) => OnEnterAsync(context, context.RestoredState as TState, cancellationToken);

        protected virtual UniTask OnEnterAsync(SceneEnterContext context, TState? restoredState, CancellationToken cancellationToken) => UniTask.CompletedTask;

        protected abstract TState? CaptureState();

        internal sealed override object? CaptureStateInternal() => CaptureState();
    }
}
