using Cysharp.Threading.Tasks;

namespace UnityKits.Navigation
{
    internal interface ILoadedScene
    {
        SceneEntrypoint? Entrypoint { get; }

        IScreenNavigator? ScreenNavigator { get; }

        void Activate();

        UniTask UnloadAsync();
    }
}
