using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    public enum BackInputResult
    {
        GoBack,

        Consumed,
    }

    public readonly struct EmptySceneParam { }

    public readonly struct EmptySceneState { }

    public abstract class SceneEntrypoint
    {
        public virtual UniTask ExitAsync(SceneExitContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => UniTask.FromResult(BackInputResult.GoBack);

        internal abstract UniTask InvokeEnterAsync(SceneEnterContext context, CancellationToken cancellationToken);

        internal abstract object InvokeCaptureState();

        internal abstract SceneEnterContext CreateEnterContext(SceneReference scene, SceneTransitionMode mode, SceneReference from, object param, object restoredState);
    }

    public abstract class SceneEntrypoint<TParam, TState> : SceneEntrypoint
        where TState : struct
    {
        public abstract UniTask EnterAsync(SceneEnterContext<TParam, TState> context, CancellationToken cancellationToken);

        public abstract TState CaptureState();

        internal sealed override UniTask InvokeEnterAsync(SceneEnterContext context, CancellationToken cancellationToken)
        {
            if (context is not SceneEnterContext<TParam, TState> typed)
            {
                throw new InvalidOperationException($"Enter context type mismatch for {context.Scene}: expected {typeof(SceneEnterContext<TParam, TState>)}, actual {context.GetType()}");
            }

            return EnterAsync(typed, cancellationToken);
        }

        internal sealed override object InvokeCaptureState() => CaptureState();

        internal sealed override SceneEnterContext CreateEnterContext(SceneReference scene, SceneTransitionMode mode, SceneReference from, object param, object restoredState)
        {
            if (param is not null && param is not TParam)
            {
                throw new InvalidOperationException($"Parameter type mismatch for {scene}: expected {typeof(TParam)}, actual {param.GetType()}. " + "Push the scene with a parameter of the type its entrypoint declares.");
            }

            if (restoredState is not null && restoredState is not TState)
            {
                throw new InvalidOperationException($"Restored state type mismatch for {scene}: expected {typeof(TState)}, actual {restoredState.GetType()}");
            }

            return new SceneEnterContext<TParam, TState>(scene, mode, from, param is null ? default : (TParam)param, restoredState is null ? (TState?)null : (TState)restoredState);
        }
    }
}
