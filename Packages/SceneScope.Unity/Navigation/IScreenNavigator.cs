using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation
{
    public interface IScreenNavigator
    {
        int Depth { get; }

        bool CanGoBack { get; }

        ScreenRoute? Current { get; }

        IReadOnlyList<ScreenRoute> History { get; }

        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ResetToAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask<TResult> InvokeAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default);

        UniTask InvokeAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        UniTask ReloadAsync(CancellationToken cancellationToken = default);

        UniTask ShutdownAsync(CancellationToken cancellationToken = default);

        void EnqueuePush(ScreenRoute route);

        void EnqueueReplace(ScreenRoute route);

        void EnqueueResetTo(ScreenRoute route);

        void EnqueuePop();
    }
}
