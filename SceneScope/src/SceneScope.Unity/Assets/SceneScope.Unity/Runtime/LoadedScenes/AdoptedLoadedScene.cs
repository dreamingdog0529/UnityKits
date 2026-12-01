using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    /// <summary>
    /// Navigator の外ですでにロードされていたシーン（エディタで直接再生したシーンなど）を、
    /// <see cref="ISceneNavigator.TryEnterLoadedSceneAsync"/> で取り込んだときのハンドルです。
    /// Navigator がロードしたものではないので、他のハンドルと違って、ロードの操作や
    /// Addressables のハンドルは持ちません。やるのは、そのシーンのエントリポイントの解決と、
    /// アクティブ化と、<see cref="SceneManager"/> 経由のアンロードだけです（直接再生した
    /// シーンは、Navigator 経由ならどう読み込まれたはずかによらず、ふつうの SceneManager の
    /// シーンです）。
    /// </summary>
    internal sealed class AdoptedLoadedScene : ILoadedScene
    {
        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;
        SceneScope.Navigation.IScreenNavigator _screenNavigator;
        bool _screenNavigatorResolved;

        public AdoptedLoadedScene(Scene scene)
        {
            Scene = scene;
        }

        public Scene Scene { get; }

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    _entrypoint = SceneEntrypointResolver.Resolve(Scene);
                    _entrypointResolved = true;
                }
                return _entrypoint;
            }
        }

        public SceneScope.Navigation.IScreenNavigator ScreenNavigator
        {
            get
            {
                if (!_screenNavigatorResolved)
                {
                    _screenNavigator = SceneEntrypointResolver.ResolveScreenNavigator(Scene);
                    _screenNavigatorResolved = true;
                }
                return _screenNavigator;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public async UniTask UnloadAsync()
        {
            if (!Scene.IsValid() || !Scene.isLoaded)
                return;

            var scene = Scene;
            // ロードされている最後の1つはアンロードできないので、先に空の受け皿シーンを
            // Unity に渡します。遷移ではふつう、置き換え先をロードしてからアンロードするので、
            // これが効くのは、取り込んだシーンが唯一残ったシーンのままアンロードされる場合だけです。
            if (SceneManager.loadedSceneCount == 1)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("Empty"));
            }

            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation != null)
            {
                await operation.ToUniTask();
            }
        }
    }
}
