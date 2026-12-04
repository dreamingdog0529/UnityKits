using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface IScreenPresentation
    {
        UniTask ShowAsync(CancellationToken cancellationToken);

        UniTask HideAsync(CancellationToken cancellationToken);

        void SetInputBlocked(bool isBlocked);
    }
}
