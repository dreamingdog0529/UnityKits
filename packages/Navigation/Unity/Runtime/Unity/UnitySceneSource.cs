using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation.Unity
{
    public abstract class UnitySceneSource : SceneSource
    {
        public static BuiltinSceneSource FromPath(string scenePath) => new(scenePath);

        protected internal abstract ValueTask<UnitySceneHandle> LoadUnityAsync(
            LocalPhysicsMode localPhysicsMode,
            int? priority,
            IProgress<float>? progress,
            CancellationToken cancellationToken
        );

        internal static LocalPhysicsMode ToLocalPhysicsMode(ScenePhysicsMode mode) =>
            mode switch
            {
                ScenePhysicsMode.Physics2D => LocalPhysicsMode.Physics2D,
                ScenePhysicsMode.Physics3D => LocalPhysicsMode.Physics3D,
                _ => LocalPhysicsMode.None,
            };
    }
}
