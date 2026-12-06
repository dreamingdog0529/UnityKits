using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    internal sealed class EnqueueScopeSceneLoader : ISceneLoader
    {
        private readonly LifetimeScope _root;
        private readonly ISceneAdditiveLoader _additiveLoader;

        public EnqueueScopeSceneLoader(LifetimeScope root, ISceneAdditiveLoader? additiveLoader = null)
        {
            _root = root != null ? root : throw new ArgumentNullException(nameof(root));
            _additiveLoader = additiveLoader ?? SceneAdditiveLoader.Default;
        }

        public async UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress)
        {
            var handle = await _additiveLoader.LoadAsync(scene, _root, paramInstaller, default, progress, CancellationToken.None);
            return new LoadedScene(handle);
        }
    }
}
