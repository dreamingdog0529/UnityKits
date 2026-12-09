using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public interface IFirebaseBackend
    {
        ValueTask<FirebaseDependencyStatus> CheckAndFixDependenciesAsync(CancellationToken cancellationToken = default);

        ValueTask<bool> EnsureAppCreatedAsync(CancellationToken cancellationToken = default);
    }
}
