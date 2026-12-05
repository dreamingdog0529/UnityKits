using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public sealed class NullFirebaseCoreInitializer : IFirebaseCoreInitializer
    {
        public static NullFirebaseCoreInitializer Instance { get; } = new();

        public UniTask<bool> EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            return UniTask.FromResult(false);
        }
    }
}
