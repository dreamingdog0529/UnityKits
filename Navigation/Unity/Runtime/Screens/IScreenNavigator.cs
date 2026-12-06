using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace UnityKits.Navigation
{
    public interface IScreenNavigator
    {
        int Count { get; }

        bool CanGoBack { get; }

        ScreenRoute? Current { get; }

        IReadOnlyList<ScreenRoute> Stack { get; }

        ReadOnlyReactiveProperty<bool> IsTransitioning { get; }

        UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask TrimHistoryAsync(CancellationToken cancellationToken = default);

        UniTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask<ScreenResult<TResult>> CallAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default);

        UniTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default);
    }
}
