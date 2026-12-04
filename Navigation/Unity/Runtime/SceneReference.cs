using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace UnityKits.Navigation
{
    public abstract class SceneReference
    {
        public abstract string Name { get; }

        public static SceneReference FromPath(string scenePath) => new BuiltinSceneReference(scenePath);

        protected internal abstract UniTask<SceneLoadHandle> LoadAsync(IProgress<float>? progress, CancellationToken cancellationToken);
    }

    public readonly struct SceneLoadHandle
    {
        private readonly Func<UniTask> _unloadAsync;

        public SceneLoadHandle(Scene scene, Func<UniTask> unloadAsync)
        {
            Scene = scene;
            _unloadAsync = unloadAsync ?? throw new ArgumentNullException(nameof(unloadAsync));
        }

        public Scene Scene { get; }

        internal UniTask UnloadAsync() => _unloadAsync();
    }
}
