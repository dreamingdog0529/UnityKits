using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    public abstract class SceneEntrypoint
    {
        public virtual UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask ExitAsync(SceneExitContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => UniTask.FromResult(BackInputResult.GoBack);

        internal virtual object? CaptureStateInternal() => null;
    }

    public abstract class SceneEntrypoint<TState> : SceneEntrypoint
        where TState : class
    {
        public sealed override UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken) => EnterAsync(context, context.RestoredState as TState, cancellationToken);

        protected virtual UniTask EnterAsync(SceneEnterContext context, TState? restoredState, CancellationToken cancellationToken) => UniTask.CompletedTask;

        protected abstract TState? CaptureState();

        internal sealed override object? CaptureStateInternal() => CaptureState();
    }
}
