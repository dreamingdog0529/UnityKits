using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.TestFixtures;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.PlayMode
{
    public class SceneNavigatorTests
    {
        private LifetimeScope _root = null!;
        private SceneNavigator _navigator = null!;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);

                _root = LifetimeScope.Create(_ => { }, "SceneNavigatorTests.Root");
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
        public IEnumerator ResetToAsync_FromEmpty_LoadsSceneAndStartsEntryPoint() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                AssertStarted(TestSceneNames.SceneA, null);
            });

        [UnityTest]
        public IEnumerator PushAsync_AddsSceneAndUnloadsPrevious() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                TestLifecycleRecorder.Clear();

                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                Assert.AreEqual(2, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded);
                AssertDisposed(TestSceneNames.SceneA);
                AssertStarted(TestSceneNames.SceneB, null);
            });

        [UnityTest]
        public IEnumerator PushAsyncWithParam_InjectsParamIntoNewScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                TestLifecycleRecorder.Clear();

                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath), new TestParam("hello"));

                AssertStarted(TestSceneNames.SceneB, "hello");
            });

        [UnityTest]
        public IEnumerator PopAsync_ReloadsPreviousSceneFresh() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                TestLifecycleRecorder.Clear();

                await _navigator.PopAsync();

                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
                AssertDisposed(TestSceneNames.SceneB);
                AssertStarted(TestSceneNames.SceneA, null);
            });

        [UnityTest]
        public IEnumerator ReplaceAsync_KeepsDepthButSwapsTopEntry() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                TestLifecycleRecorder.Clear();

                await _navigator.ReplaceAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                Assert.AreEqual(2, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                AssertDisposed(TestSceneNames.SceneB);
                AssertStarted(TestSceneNames.SceneA, null);

                await _navigator.PopAsync();

                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator ReplaceAsync_WhenStackEmpty_Throws() =>
            UniTask.ToCoroutine(() =>
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () => await _navigator.ReplaceAsync(SceneReference.FromPath(TestSceneNames.SceneAPath)));
                return UniTask.CompletedTask;
            });

        [UnityTest]
        public IEnumerator ClearHistoryAsync_DropsLowerEntriesWithoutTouchingLoadedScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                TestLifecycleRecorder.Clear();

                await _navigator.ClearHistoryAsync();

                Assert.AreEqual(1, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
                Assert.AreEqual(0, TestLifecycleRecorder.Events.Count);

                Assert.ThrowsAsync<InvalidOperationException>(async () => await _navigator.PopAsync());
            });

        [UnityTest]
        public IEnumerator ResetToAsync_UnloadsEverythingElse() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));

                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                Assert.AreEqual(1, _navigator.Depth);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
            });

        [UnityTest]
        public IEnumerator ConcurrentPush_SerializesOperations() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                var first = _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneBPath));
                var second = _navigator.PushAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));

                await UniTask.WhenAll(first, second);

                Assert.AreEqual(3, _navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
            });

        [UnityTest]
        public IEnumerator SameNameBuiltinScenes_LoadByPath_LoadsTheSpecifiedScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                Assert.AreEqual(TestSceneNames.SceneAPath, SceneManager.GetActiveScene().path);

                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.DuplicateSceneAPath));
                Assert.AreEqual(TestSceneNames.DuplicateSceneAPath, SceneManager.GetActiveScene().path);
                Assert.IsFalse(SceneManager.GetSceneByPath(TestSceneNames.SceneAPath).isLoaded);

                await _navigator.ResetToAsync(SceneReference.FromPath(TestSceneNames.SceneAPath));
                Assert.AreEqual(TestSceneNames.SceneAPath, SceneManager.GetActiveScene().path);
                Assert.IsFalse(SceneManager.GetSceneByPath(TestSceneNames.DuplicateSceneAPath).isLoaded);
            });
    }
}
