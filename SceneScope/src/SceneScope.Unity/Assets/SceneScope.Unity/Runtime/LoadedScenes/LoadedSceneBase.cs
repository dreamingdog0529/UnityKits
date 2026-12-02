using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    /// <summary>
    /// ロードされたシーンへのハンドルの共通部分です。シーンそのものと、そのシーンの
    /// コンテナからのエントリポイントと画面ナビゲーターの解決（初回だけ探して覚えます）と、
    /// アクティブ化を持ちます。アンロードの仕方だけが作られ方で違うので、派生側が用意します。
    /// </summary>
    internal abstract class LoadedSceneBase : ILoadedScene
    {
        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;
        SceneScope.Navigation.IScreenNavigator _screenNavigator;
        bool _screenNavigatorResolved;

        protected LoadedSceneBase(Scene scene) => Scene = scene;

        public Scene Scene { get; }

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    _entrypoint = SceneContainerResolver.ResolveEntrypoint(Scene);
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
                    _screenNavigator = SceneContainerResolver.ResolveScreenNavigator(Scene);
                    _screenNavigatorResolved = true;
                }
                return _screenNavigator;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public abstract UniTask UnloadAsync();
    }
}
