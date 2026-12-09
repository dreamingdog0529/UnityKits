using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Navigation
{
    public static class NavigationBackCoordinator
    {
        public static async ValueTask<bool> TryGoBackAsync(
            IScreenNavigator? screenNavigator,
            ISceneNavigator sceneNavigator,
            CancellationToken cancellationToken = default
        )
        {
            if (sceneNavigator is null)
                throw new ArgumentNullException(nameof(sceneNavigator));

            if (screenNavigator is not null && await screenNavigator.TryGoBackAsync(cancellationToken))
            {
                return true;
            }

            if (sceneNavigator is SceneNavigator concrete)
            {
                return await concrete.TryGoBackAsync(screenNavigator, cancellationToken);
            }

            return await sceneNavigator.TryGoBackAsync(cancellationToken);
        }
    }
}
