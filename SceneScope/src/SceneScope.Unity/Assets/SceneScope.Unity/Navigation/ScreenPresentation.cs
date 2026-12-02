using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope.Navigation
{
    public interface IScreenPresentation
    {
        UniTask ShowAsync(CancellationToken cancellationToken);

        UniTask HideAsync(CancellationToken cancellationToken);

        void SetInputBoundary(bool isBlocked);
    }
}
