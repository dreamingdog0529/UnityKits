using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface IScreenNavigator
    {
        int Count { get; }

        bool CanGoBack { get; }

        ScreenRoute? Current { get; }

        IReadOnlyList<ScreenRoute> Stack { get; }

        bool IsTransitioning { get; }

        event Action<bool>? IsTransitioningChanged;

        event Action<IReadOnlyList<ScreenRoute>>? StackChanged;

        event Action<ScreenTransitionEvent>? TransitionCompleted;

        ValueTask PushAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        ValueTask ReplaceAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        ValueTask ResetAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        ValueTask PopAsync(CancellationToken cancellationToken = default);

        ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        ValueTask PopToAsync<TRoute>(CancellationToken cancellationToken = default)
            where TRoute : ScreenRoute;

        ValueTask<bool> TryPopToAsync<TRoute>(CancellationToken cancellationToken = default)
            where TRoute : ScreenRoute;

        ValueTask ClearAsync(CancellationToken cancellationToken = default);

        ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default);

        ValueTask CallAsync(ScreenRoute route, CancellationToken cancellationToken = default);

        ValueTask<ScreenResult<TResult>> CallAsync<TResult>(
            ScreenRoute<TResult> route,
            CancellationToken cancellationToken = default
        );

        ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default);
    }
}
