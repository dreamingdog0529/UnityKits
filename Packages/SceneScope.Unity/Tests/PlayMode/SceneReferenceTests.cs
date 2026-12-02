using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.SceneScope.TestFixtures;

namespace UnityKits.SceneScope.Tests
{
    public class SceneReferenceTests
    {
        [UnityTest]
        public IEnumerator LoadAsync_WhenCancelled_NativeLoadContinuesInBackground() =>
            UniTask.ToCoroutine(async () =>
            {
                var existing = SceneManager.GetSceneByPath(TestSceneNames.SceneBPath);
                if (existing.IsValid() && existing.isLoaded)
                {
                    await SceneManager.UnloadSceneAsync(existing).ToUniTask();
                }

                var reference = new BuiltinSceneReference(TestSceneNames.SceneBPath);
                using var cts = new CancellationTokenSource();
                var loadTask = reference.LoadAsync(cts.Token, null);
                cts.Cancel();

                var (isCanceled, _) = await loadTask.SuppressCancellationThrow();
                Assert.IsTrue(isCanceled, "The caller observes cancellation even though the native load keeps running.");

                var loadedScene = default(Scene);
                for (var i = 0; i < 600; i++)
                {
                    loadedScene = SceneManager.GetSceneByPath(TestSceneNames.SceneBPath);
                    if (loadedScene.IsValid() && loadedScene.isLoaded)
                        break;
                    await UniTask.Yield();
                }

                Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded, "The native load finishes in the background, leaving the scene loaded without an owner.");

                await SceneManager.UnloadSceneAsync(loadedScene).ToUniTask();
            });
    }
}
