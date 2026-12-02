using System;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    internal static class SceneContainerResolver
    {
        public static SceneEntrypoint ResolveEntrypoint(Scene scene) => Resolve<SceneEntrypoint>(scene, container => container.ResolveOrDefault<SceneEntrypoint>());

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
