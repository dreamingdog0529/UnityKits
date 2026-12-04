using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using R3;

namespace UnityKits.Navigation
{
    public interface ISceneNavigator
    {
        int Depth { get; }

        SceneReference? Current { get; }

        IReadOnlyList<SceneReference> History { get; }

        ReadOnlyReactiveProperty<bool> IsTransitioning { get; }

        ReadOnlyReactiveProperty<float> TransitionProgress { get; }

        UniTask PushAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask PushAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull;

        UniTask ReplaceAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull;

        UniTask ResetToAsync(SceneReference scene, CancellationToken cancellationToken = default);

        UniTask ResetToAsync<TParam>(SceneReference scene, TParam param, CancellationToken cancellationToken = default)
            where TParam : notnull;

        UniTask PopAsync(CancellationToken cancellationToken = default);

        UniTask<bool> TryPopAsync(CancellationToken cancellationToken = default);

        UniTask ClearHistoryAsync(CancellationToken cancellationToken = default);

        UniTask<bool> HandleBackInputAsync(CancellationToken cancellationToken = default);
    }
}
