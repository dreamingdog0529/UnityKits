using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    public interface IScreenNavigator : IScreenNavigation
    {
        int Depth { get; }

        bool CanGoBack { get; }

        Route? Current { get; }

        IReadOnlyList<Route> History { get; }

        bool IsTransitioning { get; }

        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        UniTask<bool> TryBackAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryHandleBackInputAsync(CancellationToken cancellationToken = default);

        UniTask ReloadAsync(CancellationToken cancellationToken = default);

        UniTask ShutdownAsync(CancellationToken cancellationToken = default);
    }
}
