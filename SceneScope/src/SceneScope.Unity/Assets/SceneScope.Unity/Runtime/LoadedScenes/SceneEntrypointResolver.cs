using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// ロードされたシーンの <see cref="SceneEntrypoint"/> を、そのシーンにある各
    /// LifetimeScope に聞いて探します。LifetimeScope がない場合や、どれもエントリポイントを
    /// 登録していない場合は null を返します。そういうシーンには出入りの呼び出しは行われません。
    /// </summary>
    internal static class SceneEntrypointResolver
    {
        public static SceneEntrypoint Resolve(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var scope in root.GetComponentsInChildren<LifetimeScope>(true))
                {
                    var container = scope.Container;
                    if (container == null)
                        continue;
                    var entrypoint = container.ResolveOrDefault<SceneEntrypoint>();
                    if (entrypoint != null)
                        return entrypoint;
                }
            }

            return null;
        }

        /// <summary>
        /// ロードされたシーンの画面ナビゲーター（Navigation）を、エントリポイントと同じ
        /// やり方で探します。登録しているシーンがない場合は null を返します。
        /// </summary>
        public static SceneScope.Navigation.IScreenNavigator ResolveScreenNavigator(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var scope in root.GetComponentsInChildren<LifetimeScope>(true))
                {
                    var container = scope.Container;
                    if (container == null)
                        continue;
                    var screenNavigator = container.ResolveOrDefault<SceneScope.Navigation.IScreenNavigator>();
                    if (screenNavigator != null)
                        return screenNavigator;
                }
            }

            return null;
        }
    }
}
