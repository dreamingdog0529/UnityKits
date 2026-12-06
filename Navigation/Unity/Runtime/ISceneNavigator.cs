using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace UnityKits.Navigation
{
    public interface ISceneNavigator
    {
        int Count { get; }

        bool CanGoBack { get; }

        SceneSource? Current { get; }

        IReadOnlyList<SceneSource> Stack { get; }

        ReadOnlyReactiveProperty<bool> IsTransitioning { get; }

        ReadOnlyReactiveProperty<float> TransitionProgress { get; }

        UniTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default);

        UniTask PushAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        UniTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        UniTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default);

        UniTask ResetAsync<TArg>(SceneSource scene, TArg argument, CancellationToken cancellationToken = default)
            where TArg : notnull;

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask TrimHistoryAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default);
    }
}
