using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public interface IScreenPresentation
    {
        ValueTask ShowAsync(CancellationToken cancellationToken = default);

        ValueTask HideAsync(CancellationToken cancellationToken = default);

        void SetInputBlocked(bool isBlocked);
    }
}
