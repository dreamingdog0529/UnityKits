using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope
{
    public abstract class SceneEntrypoint
    {
        public virtual UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask ExitAsync(SceneExitContext context, CancellationToken cancellationToken) => UniTask.CompletedTask;

        public virtual UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => UniTask.FromResult(BackInputResult.GoBack);

        public virtual object CaptureState() => null;
    }
}
