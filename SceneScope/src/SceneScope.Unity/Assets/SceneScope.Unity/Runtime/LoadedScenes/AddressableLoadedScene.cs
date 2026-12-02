using Cysharp.Threading.Tasks;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace SceneScope
{
    internal sealed class AddressableLoadedScene : LoadedSceneBase
    {
        readonly AsyncOperationHandle<SceneInstance> _handle;

        public AddressableLoadedScene(AsyncOperationHandle<SceneInstance> handle, SceneInstance instance)
            : base(instance.Scene)
        {
            _handle = handle;
        }

        public override async UniTask UnloadAsync()
        {
            await Addressables.UnloadSceneAsync(_handle, autoReleaseHandle: true).ToUniTask();
        }
    }
}
