using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation
{
    public interface IScreenNavigator
    {
        int Depth { get; }

        bool CanGoBack { get; }

        Route? Current { get; }

        IReadOnlyList<Route> History { get; }

        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        UniTask PushAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ResetToAsync(Route route, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask<TResult> InvokeAsync<TResult>(Route<TResult> route, CancellationToken cancellationToken = default);

        UniTask InvokeAsync(Route route, CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        UniTask ReloadAsync(CancellationToken cancellationToken = default);

        UniTask ShutdownAsync(CancellationToken cancellationToken = default);

        void PostPush(Route route);

        void PostReplace(Route route);

        void PostResetTo(Route route);

        void PostPop();
    }
}
