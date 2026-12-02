using System.Threading;
using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope
{
    public enum BackInputResult
    {
        GoBack,

        Consumed,
    }
}

namespace UnityKits.SceneScope.Navigation
{
    public interface IScreenBackInputHandler
    {
        UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }
}
