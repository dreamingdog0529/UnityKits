using System;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// ロードされたシーンがコンテナへ登録したものを、そのシーンにある各 LifetimeScope に
    /// 聞いて探します。LifetimeScope がない場合や、どれも登録していない場合は null を
    /// 返します。
    /// </summary>
    internal static class SceneContainerResolver
    {
        /// <summary>
        /// そのシーンの <see cref="SceneEntrypoint"/> です。登録していないシーンでは null で、
        /// そういうシーンには出入りの呼び出しは行われません。
        /// </summary>
        public static SceneEntrypoint ResolveEntrypoint(Scene scene) => Resolve<SceneEntrypoint>(scene, container => container.ResolveOrDefault<SceneEntrypoint>());

        /// <summary>
        /// そのシーンの画面ナビゲーター（Navigation）です。登録していないシーンでは null で、
        /// そういうシーンに戻る入力は画面側へ回りません。
        /// </summary>
        public static SceneScope.Navigation.IScreenNavigator ResolveScreenNavigator(Scene scene) => Resolve<SceneScope.Navigation.IScreenNavigator>(scene, container => container.ResolveOrDefault<SceneScope.Navigation.IScreenNavigator>());

        static T Resolve<T>(Scene scene, Func<IObjectResolver, T> resolve)
            where T : class
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var scope in root.GetComponentsInChildren<LifetimeScope>(true))
                {
                    var container = scope.Container;
                    if (container == null)
                        continue;
                    var resolved = resolve(container);
                    if (resolved != null)
                        return resolved;
                }
            }

            return null;
        }
    }
}
