using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    internal sealed class BuiltinLoadedScene : LoadedSceneBase
    {
        public BuiltinLoadedScene(Scene scene)
            : base(scene) { }

        public override async UniTask UnloadAsync()
        {
            var operation = SceneManager.UnloadSceneAsync(Scene);
            if (operation == null)
            {
                throw new SceneLoadException($"Failed to begin unloading builtin scene '{Scene.name}'.");
            }
            await operation.ToUniTask();
        }
    }
}
