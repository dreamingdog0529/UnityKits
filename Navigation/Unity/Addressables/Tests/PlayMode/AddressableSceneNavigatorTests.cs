using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.TestFixtures;
using VContainer.Unity;

namespace UnityKits.Navigation.Addressables.Tests.PlayMode
{
    public class AddressableSceneNavigatorTests
    {
        private LifetimeScope _root = null!;
        private SceneNavigator _navigator = null!;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);

                _root = LifetimeScope.Create(_ => { }, "AddressableSceneNavigatorTests.Root");
                _navigator = new SceneNavigator(_root);
            });

        [UnityTearDown]
        public IEnumerator TearDown() =>
            UniTask.ToCoroutine(async () =>
            {
                _navigator.Dispose();
                if (_root != null)
                {
                    UnityEngine.Object.Destroy(_root.gameObject);
                }

                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);
            });

        private static async UniTask ForceUnloadIfLoadedAsync(string sceneName)
        {
            var scene = SceneManager.GetSceneByName(sceneName);
            if (scene.IsValid() && scene.isLoaded)
            {
                await SceneManager.UnloadSceneAsync(scene).ToUniTask();
            }
        }

        private static void AssertStarted(string sceneName, string? expectedParamValue)
        {
            foreach (var e in TestLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == TestLifecycleEventKind.Started)
                {
                    Assert.AreEqual(expectedParamValue, e.ParamValue);
                    return;
                }
            }

            Assert.Fail($"Expected a Started event for scene '{sceneName}'.");
        }

        private static void AssertDisposed(string sceneName)
        {
            foreach (var e in TestLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == TestLifecycleEventKind.Disposed)
                {
                    return;
                }
            }

            Assert.Fail($"Expected a Disposed event for scene '{sceneName}'.");
        }

        [UnityTest]
        public IEnumerator AddressableSceneReference_LoadsAndUnloadsCorrectly() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new AddressableSceneReference(TestSceneNames.AddressableSceneAddress));

                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.AddressableScene, SceneManager.GetActiveScene().name);
                AssertStarted(TestSceneNames.AddressableScene, null);

                TestLifecycleRecorder.Clear();
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded);
                AssertDisposed(TestSceneNames.AddressableScene);

                TestLifecycleRecorder.Clear();
                await _navigator.PopAsync();

                Assert.AreEqual(TestSceneNames.AddressableScene, SceneManager.GetActiveScene().name);
                AssertStarted(TestSceneNames.AddressableScene, null);
            });
    }
}
