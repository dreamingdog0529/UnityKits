using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    public enum BackInputResult
    {
        GoBack,

        Consumed,
    }
}

namespace SceneScope.Navigation
{
    public interface IScreenBackInputHandler
    {
        UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }
}
