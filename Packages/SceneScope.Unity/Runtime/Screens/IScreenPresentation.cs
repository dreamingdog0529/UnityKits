using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope
{
    public interface IScreenPresentation
    {
        UniTask ShowAsync(CancellationToken cancellationToken);

        UniTask HideAsync(CancellationToken cancellationToken);

        void SetInputBlocked(bool isBlocked);
    }
}
