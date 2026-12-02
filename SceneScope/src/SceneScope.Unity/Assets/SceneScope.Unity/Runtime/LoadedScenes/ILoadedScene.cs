using Cysharp.Threading.Tasks;

namespace SceneScope
{
    internal interface ILoadedScene
    {
        SceneEntrypoint Entrypoint { get; }

        SceneScope.Navigation.IScreenNavigator ScreenNavigator { get; }

        void Activate();

        UniTask UnloadAsync();
    }
}
