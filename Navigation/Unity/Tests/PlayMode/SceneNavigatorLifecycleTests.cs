using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.TestFixtures;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.PlayMode
{
    public class SceneNavigatorLifecycleTests
    {
        private LifetimeScope _root = null!;
        private SceneNavigator _navigator = null!;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);

                _root = LifetimeScope.Create(_ => { }, "SceneNavigatorLifecycleTests.Root");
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
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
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

        private static string Ref(string scenePath) => SceneSource.FromPath(scenePath).ToString()!;

        private static TestSceneEvent? FindEvent(string sceneName, TestSceneEventKind kind)
        {
            foreach (var e in TestSceneLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == kind)
                {
                    return e;
                }
            }

            return null;
        }

        private static void AssertEntered(string sceneName, NavigationMode mode, string? paramValue, int? restoredValue)
        {
            var e = FindEvent(sceneName, TestSceneEventKind.Entered);
            Assert.IsTrue(e.HasValue);
            Assert.AreEqual(mode, e!.Value.Mode);
            Assert.AreEqual(paramValue, e.Value.ParamValue);
            Assert.AreEqual(restoredValue, e.Value.RestoredValue);
        }

        private static void AssertExited(string sceneName, NavigationMode mode, string toScenePath)
        {
            var e = FindEvent(sceneName, TestSceneEventKind.Exited);
            Assert.IsTrue(e.HasValue);
            Assert.AreEqual(mode, e!.Value.Mode);
            Assert.AreEqual(Ref(toScenePath), e.Value.ToScene);
        }

        [UnityTest]
        public IEnumerator Push_CapturesOutgoingState_Pop_RestoresIt() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath), new TestParam("a-param"));
                TestSceneLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.NextCaptureValue = 42;

                await _navigator.PushAsync(SceneSource.FromPath(TestSceneNames.SceneBPath));

                var captured = FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured);
                Assert.IsTrue(captured.HasValue);
                Assert.AreEqual(42, captured!.Value.CapturedValue);
                AssertExited(TestSceneNames.SceneA, NavigationMode.Push, TestSceneNames.SceneBPath);
                AssertEntered(TestSceneNames.SceneB, NavigationMode.Push, null, null);

                TestSceneLifecycleRecorder.Clear();
                await _navigator.PopAsync();

                AssertExited(TestSceneNames.SceneB, NavigationMode.Back, TestSceneNames.SceneAPath);
                AssertEntered(TestSceneNames.SceneA, NavigationMode.Back, "a-param", 42);
            });

        [UnityTest]
        public IEnumerator Replace_ExitsOutgoingWithoutCapturing() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath), new TestParam("a-param"));
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ReplaceAsync(SceneSource.FromPath(TestSceneNames.SceneBPath));

                AssertExited(TestSceneNames.SceneA, NavigationMode.Replace, TestSceneNames.SceneBPath);
                Assert.IsFalse(FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured).HasValue);
                var entered = FindEvent(TestSceneNames.SceneB, TestSceneEventKind.Entered);
                Assert.IsTrue(entered.HasValue);
                Assert.AreEqual(NavigationMode.Replace, entered!.Value.Mode);
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), entered.Value.FromScene);
            });

        [UnityTest]
        public IEnumerator ResetTo_ExitsLoadedScenes() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneSource.FromPath(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath));

                AssertExited(TestSceneNames.SceneB, NavigationMode.Reset, TestSceneNames.SceneAPath);
                AssertEntered(TestSceneNames.SceneA, NavigationMode.Reset, null, null);
                Assert.AreEqual(1, _navigator.Count);
            });

        [UnityTest]
        public IEnumerator TryGoBackAsync_ConsumedByFrontmostScene_DoesNotPop() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneSource.FromPath(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.BackHandlingToReturn = BackHandling.Handled;

                var handled = await _navigator.TryGoBackAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(2, _navigator.Count);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator TryGoBackAsync_GoBack_Pops() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneSource.FromPath(TestSceneNames.SceneBPath));

                var handled = await _navigator.TryGoBackAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(1, _navigator.Count);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator TryGoBackAsync_GoBackOnSingleScene_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetAsync(SceneSource.FromPath(TestSceneNames.SceneAPath));

                var handled = await _navigator.TryGoBackAsync();

                Assert.IsFalse(handled);
                Assert.AreEqual(1, _navigator.Count);
            });

        [UnityTest]
        public IEnumerator TryGoBackAsync_WithNoScenes_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                var handled = await _navigator.TryGoBackAsync();

                Assert.IsFalse(handled);
            });
    }
}
