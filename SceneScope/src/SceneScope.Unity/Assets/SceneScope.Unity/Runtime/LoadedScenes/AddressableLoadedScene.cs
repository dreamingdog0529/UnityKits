using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    internal sealed class AddressableLoadedScene : ILoadedScene
    {
        readonly AsyncOperationHandle<SceneInstance> _handle;
        readonly SceneInstance _instance;

        SceneEntrypoint _entrypoint;
        bool _entrypointResolved;

        public AddressableLoadedScene(
            AsyncOperationHandle<SceneInstance> handle,
            SceneInstance instance
        )
        {
            _handle = handle;
            _instance = instance;
        }

        public Scene Scene => _instance.Scene;

        public SceneEntrypoint Entrypoint
        {
            get
            {
                if (!_entrypointResolved)
                {
                    _entrypoint = SceneEntrypointResolver.Resolve(Scene);
                    _entrypointResolved = true;
                }
                return _entrypoint;
            }
        }

        public void Activate() => SceneManager.SetActiveScene(Scene);

        public async UniTask UnloadAsync()
        {
            await Addressables.UnloadSceneAsync(_handle, autoReleaseHandle: true).ToUniTask();
        }
    }
}
