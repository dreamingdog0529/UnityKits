using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope
{
    internal sealed class EnqueueScopeSceneLoader : ISceneLoader
    {
        readonly LifetimeScope _root;

        public EnqueueScopeSceneLoader(LifetimeScope root)
        {
            _root = root != null ? root : throw new ArgumentNullException(nameof(root));
        }

        public async UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            using (LifetimeScope.EnqueueParent(_root))
            using (LifetimeScope.Enqueue(paramInstaller))
            {
                return await scene.LoadAsync(CancellationToken.None, progress);
            }
        }
    }
}
