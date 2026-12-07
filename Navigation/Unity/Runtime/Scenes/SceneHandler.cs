using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public abstract class SceneHandler
    {
        public virtual ValueTask OnEnterAsync(SceneEnterContext context, CancellationToken cancellationToken) =>
            default;

        public virtual ValueTask OnExitAsync(SceneExitContext context, CancellationToken cancellationToken) => default;

        public virtual ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) =>
            new(BackHandling.Propagate);

        internal virtual object? CaptureStateInternal() => null;
    }

    public abstract class SceneHandler<TState> : SceneHandler
        where TState : class
    {
        public sealed override ValueTask OnEnterAsync(SceneEnterContext context, CancellationToken cancellationToken) =>
            OnEnterAsync(context, context.RestoredState as TState, cancellationToken);

        protected virtual ValueTask OnEnterAsync(
            SceneEnterContext context,
            TState? restoredState,
            CancellationToken cancellationToken
        ) => default;

        protected abstract TState? CaptureState();

        internal sealed override object? CaptureStateInternal() => CaptureState();
    }
}
