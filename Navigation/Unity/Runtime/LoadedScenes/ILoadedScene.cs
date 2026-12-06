using System.Collections.Generic;
using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    internal interface ILoadedScene
    {
        SceneEntrypoint? Entrypoint { get; }

        IScreenNavigator? ScreenNavigator { get; }

        IReadOnlyList<IUniTaskAsyncDisposable> AsyncCleanups { get; }

        void Activate();

        UniTask UnloadAsync();
    }
}
