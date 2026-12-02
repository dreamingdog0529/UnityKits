using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;

namespace SceneScope
{
    internal sealed class AdoptedLoadedScene : LoadedSceneBase
    {
        public AdoptedLoadedScene(Scene scene)
            : base(scene) { }

        public override async UniTask UnloadAsync()
        {
            if (!Scene.IsValid() || !Scene.isLoaded)
                return;

            var scene = Scene;
            // ロードされている最後の1つはアンロードできないため、先に空の受け皿シーンを作る
            if (SceneManager.loadedSceneCount == 1)
            {
                SceneManager.SetActiveScene(SceneManager.CreateScene("Empty"));
            }

            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation != null)
            {
                await operation.ToUniTask();
            }
        }
    }
}
