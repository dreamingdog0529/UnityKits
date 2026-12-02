using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope.Navigation
{
    public enum ScreenBackInputResult
    {
        GoBack,

        Consumed,
    }

    public interface IScreenBackInputHandler
    {
        UniTask<ScreenBackInputResult> HandleBackInputAsync(CancellationToken cancellationToken);
    }
}
