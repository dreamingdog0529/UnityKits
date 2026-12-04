using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace UnityKits.Navigation
{
    public interface IScreenNavigator
    {
        int Depth { get; }

        ScreenRoute? Current { get; }

        IReadOnlyList<ScreenRoute> History { get; }

        ReadOnlyReactiveProperty<bool> IsTransitioning { get; }

        UniTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask ResetToAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        UniTask<ScreenResult<TResult>> CallAsync<TResult>(ScreenRoute<TResult> route, CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);
    }
}
