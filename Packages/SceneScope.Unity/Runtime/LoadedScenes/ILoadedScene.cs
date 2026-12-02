using Cysharp.Threading.Tasks;

namespace UnityKits.SceneScope
{
    internal interface ILoadedScene
    {
        SceneEntrypoint Entrypoint { get; }

        UnityKits.SceneScope.Navigation.IScreenNavigator ScreenNavigator { get; }

        void Activate();

        UniTask UnloadAsync();
    }
}
