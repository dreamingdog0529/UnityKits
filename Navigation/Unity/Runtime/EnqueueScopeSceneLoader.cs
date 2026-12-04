using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    internal sealed class EnqueueScopeSceneLoader : ISceneLoader
    {
        private readonly LifetimeScope _root;

        public EnqueueScopeSceneLoader(LifetimeScope root)
        {
            _root = root != null ? root : throw new ArgumentNullException(nameof(root));
        }

        public async UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            using (LifetimeScope.EnqueueParent(_root))
            using (LifetimeScope.Enqueue(paramInstaller))
            {
                var handle = await scene.LoadAsync(progress, CancellationToken.None);
                return new LoadedScene(handle);
            }
        }
    }
}
