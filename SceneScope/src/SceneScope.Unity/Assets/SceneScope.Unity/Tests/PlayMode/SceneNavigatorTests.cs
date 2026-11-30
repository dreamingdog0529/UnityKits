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
    /// テストシーン（TestSceneA / TestSceneB / TestSceneAddressable）は、SceneScope/Setup/
    /// Create PlayMode Test Scenes メニューで先に作っておく必要があります。各シーンには
    /// <see cref="TestLifetimeScope"/> と <see cref="TestEntryPoint"/> だけが入っていて、
    /// TestEntryPoint が開始と破棄のたびに <see cref="TestLifecycleRecorder"/> へ記録します。
    /// </summary>
    public class SceneNavigatorTests
    {
        LifetimeScope root;
        SceneNavigator navigator;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);

                root = LifetimeScope.Create(_ => { }, "SceneNavigatorTests.Root");
                navigator = new SceneNavigator(root);
            });

        [UnityTearDown]
        public IEnumerator TearDown() =>
            UniTask.ToCoroutine(async () =>
            {
                navigator.Dispose();
                if (root != null)
                {
                    UnityEngine.Object.Destroy(root.gameObject);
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

        static void AssertStarted(string sceneName, string expectedParamValue)
        {
            foreach (var e in TestLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == TestLifecycleEventKind.Started)
                {
                    Assert.AreEqual(
                        expectedParamValue,
                        e.ParamValue,
                        $"Unexpected param value recorded for scene '{sceneName}'."
                    );
                    return;
                }
            }
            Assert.Fail($"Expected a Started event for scene '{sceneName}'.");
        }

        static void AssertDisposed(string sceneName)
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
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                Assert.AreEqual(1, navigator.Depth);
                Assert.IsFalse(navigator.CanGoBack);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                AssertStarted(TestSceneNames.SceneA, null);
            });

        [UnityTest]
        public IEnumerator PushAsync_AddsSceneAndUnloadsPrevious() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                TestLifecycleRecorder.Clear();

                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));

                Assert.AreEqual(2, navigator.Depth);
                Assert.IsTrue(navigator.CanGoBack);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded);
                AssertDisposed(TestSceneNames.SceneA);
                AssertStarted(TestSceneNames.SceneB, null);
            });

        [UnityTest]
        public IEnumerator PushAsyncWithParam_InjectsParamIntoNewScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                TestLifecycleRecorder.Clear();

                await navigator.PushAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneBPath),
                    new TestParam("hello")
                );

                AssertStarted(TestSceneNames.SceneB, "hello");
            });

        [UnityTest]
        public IEnumerator PopAsync_ReloadsPreviousSceneFresh() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                TestLifecycleRecorder.Clear();

                await navigator.PopAsync();

                Assert.AreEqual(1, navigator.Depth);
                Assert.IsFalse(navigator.CanGoBack);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
                AssertDisposed(TestSceneNames.SceneB);
                // 作り直し方式です。下のシーンはその情報から読み直されるので、Started がもう一度記録されます。
                AssertStarted(TestSceneNames.SceneA, null);
            });

        [UnityTest]
        public IEnumerator ReplaceAsync_KeepsDepthButSwapsTopEntry() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                TestLifecycleRecorder.Clear();

                await navigator.ReplaceAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                Assert.AreEqual(2, navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                AssertDisposed(TestSceneNames.SceneB);
                AssertStarted(TestSceneNames.SceneA, null);

                await navigator.PopAsync();

                Assert.AreEqual(1, navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
            });

        [UnityTest]
        public IEnumerator ReplaceAsync_WhenStackEmpty_Throws() =>
            UniTask.ToCoroutine(() =>
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await navigator.ReplaceAsync(
                        new BuiltinSceneReference(TestSceneNames.SceneAPath)
                    )
                );
                return UniTask.CompletedTask;
            });

        [UnityTest]
        public IEnumerator ClearHistoryAsync_DropsLowerEntriesWithoutTouchingLoadedScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                Assert.IsTrue(navigator.CanGoBack);
                TestLifecycleRecorder.Clear();

                await navigator.ClearHistoryAsync();

                Assert.AreEqual(1, navigator.Depth);
                Assert.IsFalse(navigator.CanGoBack);
                Assert.AreEqual(TestSceneNames.SceneB, SceneManager.GetActiveScene().name);
                Assert.AreEqual(
                    0,
                    TestLifecycleRecorder.Events.Count,
                    "ClearHistoryAsync should not touch loaded state."
                );

                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await navigator.PopAsync()
                );
            });

        [UnityTest]
        public IEnumerator ResetToAsync_UnloadsEverythingElse() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));

                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                Assert.AreEqual(1, navigator.Depth);
                Assert.IsFalse(navigator.CanGoBack);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
            });

        [UnityTest]
        public IEnumerator ConcurrentPush_SerializesOperations() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                var first = navigator.PushAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );
                var second = navigator.PushAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneAPath)
                );

                await UniTask.WhenAll(first, second);

                Assert.AreEqual(3, navigator.Depth);
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);
                Assert.IsFalse(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
            });

        [UnityTest]
        public IEnumerator AddressableSceneReference_LoadsAndUnloadsCorrectly() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );

                Assert.AreEqual(1, navigator.Depth);
                Assert.AreEqual(
                    TestSceneNames.AddressableScene,
                    SceneManager.GetActiveScene().name
                );
                AssertStarted(TestSceneNames.AddressableScene, null);

                TestLifecycleRecorder.Clear();
                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                Assert.IsFalse(
                    SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded
                );
                AssertDisposed(TestSceneNames.AddressableScene);

                TestLifecycleRecorder.Clear();
                await navigator.PopAsync();

                Assert.AreEqual(
                    TestSceneNames.AddressableScene,
                    SceneManager.GetActiveScene().name
                );
                AssertStarted(TestSceneNames.AddressableScene, null);
            });

        [UnityTest]
        public IEnumerator SameNameBuiltinScenes_LoadByPath_LoadsTheSpecifiedScene() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                Assert.AreEqual(TestSceneNames.SceneAPath, SceneManager.GetActiveScene().path);

                await navigator.ResetToAsync(
                    new BuiltinSceneReference(TestSceneNames.DuplicateSceneAPath)
                );
                Assert.AreEqual(
                    TestSceneNames.DuplicateSceneAPath,
                    SceneManager.GetActiveScene().path
                );
                Assert.IsFalse(
                    SceneManager.GetSceneByPath(TestSceneNames.SceneAPath).isLoaded,
                    "Loading the same-named scene from the other folder must not keep this one loaded."
                );

                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                Assert.AreEqual(TestSceneNames.SceneAPath, SceneManager.GetActiveScene().path);
                Assert.IsFalse(
                    SceneManager.GetSceneByPath(TestSceneNames.DuplicateSceneAPath).isLoaded
                );
            });
    }
}
