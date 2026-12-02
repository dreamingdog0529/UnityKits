using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    public interface IScreenLifecycleHandler
    {
        UniTask InitializeAsync(ScreenInitializationContext context, CancellationToken cancellationToken);

        UniTask TerminateAsync(CancellationToken cancellationToken);
    }

    public interface IScreenLifecycleHandler<TRoute> : IScreenLifecycleHandler
        where TRoute : Route
    {
        UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken);

        UniTask ActivateAsync(TRoute route, ScreenActivityContext context, CancellationToken cancellationToken);

        UniTask DeactivateAsync(CancellationToken cancellationToken);
    }

    public interface IScreenLifecycleHandler<TRoute, TResult> : IScreenLifecycleHandler
        where TRoute : Route<TResult>
    {
        UniTask PrepareAsync(TRoute route, ScreenPreparationContext context, CancellationToken cancellationToken);

        UniTask ActivateAsync(TRoute route, ScreenActivityContext<TResult> context, CancellationToken cancellationToken);

        UniTask DeactivateAsync(CancellationToken cancellationToken);
    }

    public interface IScreenStateCapture
    {
        object? CaptureState();
    }
}
