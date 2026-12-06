using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.TestFixtures;

namespace UnityKits.Navigation.Tests.PlayMode
{
    public class SceneReferenceTests
    {
        private const int MaxWaitFrames = 600;

        [UnityTest]
        public IEnumerator LoadAsync_WhenCanceled_NativeLoadContinuesInBackground() =>
            UniTask.ToCoroutine(async () =>
            {
                var existing = SceneManager.GetSceneByPath(TestSceneNames.SceneBPath);
                if (existing.IsValid() && existing.isLoaded)
                {
                    await SceneManager.UnloadSceneAsync(existing).ToUniTask();
                }

                var reference = new BuiltinSceneReference(TestSceneNames.SceneBPath);
                using var cts = new CancellationTokenSource();
                var loadTask = reference.LoadAsync(null, cts.Token);
                cts.Cancel();

                var (isCanceled, _) = await loadTask.SuppressCancellationThrow();
                Assert.IsTrue(isCanceled);

                var loadedScene = default(Scene);
                for (var i = 0; i < MaxWaitFrames; i++)
                {
                    loadedScene = SceneManager.GetSceneByPath(TestSceneNames.SceneBPath);
                    if (loadedScene.IsValid() && loadedScene.isLoaded)
                        break;
                    await UniTask.Yield();
                }

                Assert.IsTrue(loadedScene.IsValid() && loadedScene.isLoaded);

                await SceneManager.UnloadSceneAsync(loadedScene).ToUniTask();
            });

        [UnityTest]
        public IEnumerator SceneAdditiveLoader_LoadsAndUnloadsIdempotently() =>
            UniTask.ToCoroutine(async () =>
            {
                var existing = SceneManager.GetSceneByPath(TestSceneNames.SceneBPath);
                if (existing.IsValid() && existing.isLoaded)
                {
                    await SceneManager.UnloadSceneAsync(existing).ToUniTask();
                }

                var loader = new SceneAdditiveLoader();
                var handle = await loader.LoadAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                Assert.IsTrue(handle.Scene.IsValid() && handle.Scene.isLoaded);
                Assert.IsFalse(handle.IsUnloaded);

                await handle.UnloadAsync();
                await handle.DisposeAsync();

                Assert.IsTrue(handle.IsUnloaded);
                Assert.IsFalse(SceneManager.GetSceneByPath(TestSceneNames.SceneBPath).isLoaded);
            });
    }
}
