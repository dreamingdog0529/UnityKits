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

        private static string Ref(string scenePath) => SceneReference.FromPath(scenePath).ToString()!;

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

        private static void AssertEntered(string sceneName, SceneTransitionMode mode, string? paramValue, int? restoredValue)
        {
            var e = FindEvent(sceneName, TestSceneEventKind.Entered);
            Assert.IsTrue(e.HasValue);
            Assert.AreEqual(mode, e!.Value.Mode);
            Assert.AreEqual(paramValue, e.Value.ParamValue);
            Assert.AreEqual(restoredValue, e.Value.RestoredValue);
        }

        private static void AssertExited(string sceneName, SceneTransitionMode mode, string toScenePath)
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
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath), new TestParam("a-param"));
                TestSceneLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.NextCaptureValue = 42;

                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                var captured = FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured);
                Assert.IsTrue(captured.HasValue);
                Assert.AreEqual(42, captured!.Value.CapturedValue);
                AssertExited(TestSceneNames.SceneA, SceneTransitionMode.Push, TestSceneNames.SceneBPath);
                AssertEntered(TestSceneNames.SceneB, SceneTransitionMode.Push, null, null);

                TestSceneLifecycleRecorder.Clear();
                await _navigator.PopAsync();

                AssertExited(TestSceneNames.SceneB, SceneTransitionMode.Back, TestSceneNames.SceneAPath);
                AssertEntered(TestSceneNames.SceneA, SceneTransitionMode.Back, "a-param", 42);
            });

        [UnityTest]
        public IEnumerator Replace_ExitsOutgoingWithoutCapturing() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath), new TestParam("a-param"));
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ReplaceAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                AssertExited(TestSceneNames.SceneA, SceneTransitionMode.Replace, TestSceneNames.SceneBPath);
                Assert.IsFalse(FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured).HasValue);
                var entered = FindEvent(TestSceneNames.SceneB, TestSceneEventKind.Entered);
                Assert.IsTrue(entered.HasValue);
                Assert.AreEqual(SceneTransitionMode.Replace, entered!.Value.Mode);
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), entered.Value.FromScene);
            });

        [UnityTest]
        public IEnumerator ResetTo_ExitsLoadedScenes() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                AssertExited(TestSceneNames.SceneB, SceneTransitionMode.Reset, TestSceneNames.SceneAPath);
                AssertEntered(TestSceneNames.SceneA, SceneTransitionMode.Reset, null, null);
                Assert.AreEqual(1, _navigator.Depth);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_ConsumedByFrontmostScene_DoesNotPop() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.BackInputResultToReturn = BackInputResult.Consumed;

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(2, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_GoBack_Pops() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_GoBackOnSingleScene_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsFalse(handled);
                Assert.AreEqual(1, _navigator.Depth);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_WithNoScenes_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsFalse(handled);
            });
    }
}
