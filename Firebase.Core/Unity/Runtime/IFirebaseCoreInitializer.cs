using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public interface IFirebaseCoreInitializer
    {
        UniTask<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default);
    }
}
