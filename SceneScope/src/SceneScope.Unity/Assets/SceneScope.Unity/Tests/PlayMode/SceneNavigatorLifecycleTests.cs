using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SceneScope.TestFixtures;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace SceneScope.Tests
{
    /// <summary>
    /// どのテストシーンの <see cref="TestLifetimeScope"/> も、
    /// <see cref="TestSceneLifecycleRecorder"/> へ記録する
    /// <see cref="TestSceneEntrypoint"/> を登録します。
    /// </summary>
    public class SceneNavigatorLifecycleTests
    {
        LifetimeScope _root;
        SceneNavigator _navigator;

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

        static async UniTask ForceUnloadIfLoadedAsync(string sceneName)
        {
            var scene = SceneManager.GetSceneByName(sceneName);
            if (scene.IsValid() && scene.isLoaded)
            {
                await SceneManager.UnloadSceneAsync(scene).ToUniTask();
            }
        }

        static string Ref(string scenePath) => new BuiltinSceneReference(scenePath).ToString();

        static TestSceneEvent? FindEvent(string sceneName, TestSceneEventKind kind)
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

        static void AssertEntered(
            string sceneName,
            SceneTransitionMode mode,
            string paramValue,
            int? restoredValue
        )
        {
            var e = FindEvent(sceneName, TestSceneEventKind.Entered);
            Assert.IsTrue(e.HasValue, $"Expected an Entered event for scene '{sceneName}'.");
            Assert.AreEqual(mode, e.Value.Mode, $"Unexpected enter mode for scene '{sceneName}'.");
            Assert.AreEqual(
                paramValue,
                e.Value.ParamValue,
                $"Unexpected param for scene '{sceneName}'."
            );
            Assert.AreEqual(
                restoredValue,
                e.Value.RestoredValue,
                $"Unexpected restored state for scene '{sceneName}'."
            );
        }

        static void AssertExited(string sceneName, SceneTransitionMode mode, string toScenePath)
        {
            var e = FindEvent(sceneName, TestSceneEventKind.Exited);
            Assert.IsTrue(e.HasValue, $"Expected an Exited event for scene '{sceneName}'.");
            Assert.AreEqual(mode, e.Value.Mode, $"Unexpected exit mode for scene '{sceneName}'.");
            Assert.AreEqual(
                Ref(toScenePath),
                e.Value.ToScene,
                $"Unexpected exit destination for scene '{sceneName}'."
            );
        }

        static int CountStarted(string sceneName)
        {
            var count = 0;
            foreach (var e in TestLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == TestLifecycleEventKind.Started)
                {
                    count++;
                }
            }
            return count;
        }

        [UnityTest]
        public IEnumerator Push_CapturesOutgoingState_Pop_RestoresIt() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneAPath),
                    new TestParam("a-param")
                );
                TestSceneLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.NextCaptureValue = 42;

                await _navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));

                var captured = FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured);
                Assert.IsTrue(captured.HasValue, "Expected scene A to capture its state on Push.");
                Assert.AreEqual(42, captured.Value.CapturedValue);
                AssertExited(
                    TestSceneNames.SceneA,
                    SceneTransitionMode.Push,
                    TestSceneNames.SceneBPath
                );
                AssertEntered(TestSceneNames.SceneB, SceneTransitionMode.Push, null, null);

                TestSceneLifecycleRecorder.Clear();
                await _navigator.PopAsync();

                AssertExited(
                    TestSceneNames.SceneB,
                    SceneTransitionMode.Back,
                    TestSceneNames.SceneAPath
                );
                AssertEntered(TestSceneNames.SceneA, SceneTransitionMode.Back, "a-param", 42);
            });

        [UnityTest]
        public IEnumerator Replace_ExitsOutgoingWithoutCapturing() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneAPath),
                    new TestParam("a-param")
                );
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ReplaceAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));

                AssertExited(
                    TestSceneNames.SceneA,
                    SceneTransitionMode.Replace,
                    TestSceneNames.SceneBPath
                );
                Assert.IsFalse(
                    FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured).HasValue,
                    "Replace must not capture the outgoing scene's state."
                );
                var entered = FindEvent(TestSceneNames.SceneB, TestSceneEventKind.Entered);
                Assert.IsTrue(entered.HasValue, "Expected an Entered event for scene B.");
                Assert.AreEqual(SceneTransitionMode.Replace, entered.Value.Mode);
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), entered.Value.FromScene);
            });

        [UnityTest]
        public IEnumerator ResetTo_ExitsLoadedScenes() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.Clear();

                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                AssertExited(
                    TestSceneNames.SceneB,
                    SceneTransitionMode.Reset,
                    TestSceneNames.SceneAPath
                );
                AssertEntered(TestSceneNames.SceneA, SceneTransitionMode.Reset, null, null);
                Assert.AreEqual(1, _navigator.Depth);
            });

        [UnityTest]
        public IEnumerator Overlay_PushKeepsSceneBelowAlive_PopReusesItWithoutRestore() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );

                Assert.IsFalse(
                    FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Exited).HasValue,
                    "Pushing onto a stacked layer must not exit the scene below."
                );
                Assert.IsFalse(
                    FindEvent(TestSceneNames.SceneA, TestSceneEventKind.Captured).HasValue,
                    "Pushing onto a stacked layer must not capture the scene below."
                );

                TestSceneLifecycleRecorder.Clear();
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );

                Assert.IsFalse(
                    FindEvent(TestSceneNames.SceneB, TestSceneEventKind.Exited).HasValue,
                    "Pushing onto a stacked layer must not exit the scene below in the same layer."
                );
                Assert.IsFalse(
                    FindEvent(TestSceneNames.SceneB, TestSceneEventKind.Captured).HasValue,
                    "Pushing onto a stacked layer must not capture the scene below in the same layer."
                );
                AssertEntered(
                    TestSceneNames.AddressableScene,
                    SceneTransitionMode.Push,
                    null,
                    null
                );

                TestSceneLifecycleRecorder.Clear();
                TestLifecycleRecorder.Clear();
                await _navigator.PopAsync(SceneLayer.Overlay);

                AssertExited(
                    TestSceneNames.AddressableScene,
                    SceneTransitionMode.Back,
                    TestSceneNames.SceneBPath
                );
                AssertEntered(TestSceneNames.SceneB, SceneTransitionMode.Back, null, null);
                Assert.AreEqual(
                    0,
                    CountStarted(TestSceneNames.SceneB),
                    "The scene below in a stacked layer must be reused as-is, not reloaded."
                );
                Assert.IsTrue(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_ConsumedByFrontmostScene_DoesNotPop() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                TestSceneLifecycleRecorder.BackInputResultToReturn = BackInputResult.Consumed;

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(2, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_GoBack_PopsFrontmostLayer() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(0, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator HandleBackInputAsync_GoBackOnSingleScreenScene_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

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
