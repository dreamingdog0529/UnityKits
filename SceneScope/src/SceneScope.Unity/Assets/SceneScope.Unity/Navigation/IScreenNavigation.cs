using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    public interface IScreenNavigation
    {
        UniTask PushAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ReplaceAsync(Route route, CancellationToken cancellationToken = default);

        UniTask ResetAsync(Route route, CancellationToken cancellationToken = default);

        UniTask BackAsync(CancellationToken cancellationToken = default);

        UniTask<TResult> InvokeAsync<TResult>(Route<TResult> route, CancellationToken cancellationToken = default);

        UniTask InvokeAsync(Route route, CancellationToken cancellationToken = default);

        void PostPush(Route route);

        void PostReplace(Route route);

        void PostReset(Route route);

        void PostBack();
    }
}
