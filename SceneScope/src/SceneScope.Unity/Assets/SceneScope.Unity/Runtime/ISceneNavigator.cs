using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    public interface ISceneNavigator
    {
        int Depth { get; }

        bool CanGoBack { get; }

        SceneReference Current { get; }

        bool IsTransitioning { get; }

        float TransitionProgress { get; }

        IReadOnlyAsyncReactiveProperty<bool> IsTransitioningState { get; }

        IReadOnlyAsyncReactiveProperty<float> TransitionProgressState { get; }

        UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask PushAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ResetToAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryEnterLoadedSceneAsync(CancellationToken cancellationToken = default);
    }
}
