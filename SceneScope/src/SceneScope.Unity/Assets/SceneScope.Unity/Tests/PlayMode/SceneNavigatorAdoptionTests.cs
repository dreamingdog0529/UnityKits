using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SceneScope.TestFixtures;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace SceneScope.Tests
{
    public class SceneNavigatorAdoptionTests
    {
        const string SampleSceneName = "SampleScene";
        const string SampleScenePath = "Assets/Scenes/SampleScene.unity";
        const string DynamicSceneName = "AdoptedScene";
        const string ScopelessSceneName = "ScopelessScene";

        LifetimeScope root;
        SceneNavigator navigator;
        Scene dynamicScene;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);
                await ForceUnloadIfLoadedAsync(SampleSceneName);
                await ForceUnloadIfLoadedAsync(DynamicSceneName);
                await ForceUnloadIfLoadedAsync(ScopelessSceneName);

                root = LifetimeScope.Create(_ => { }, "SceneNavigatorAdoptionTests.Root");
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
                await ForceUnloadIfLoadedAsync(SampleSceneName);
                await ForceUnloadIfLoadedAsync(DynamicSceneName);
                await ForceUnloadIfLoadedAsync(ScopelessSceneName);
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

        /// <summary>
        /// エディタでシーンを直接再生する状況を再現します。シーンとそのスコープは
        /// Navigator なしで作って（スコープの親はアプリのルートで、VContainerSettings や
        /// 親への参照が用意する形と同じです）、そのシーンをアクティブにします。
        /// </summary>
        TestLifetimeScope CreateStandaloneScene(string sceneName)
        {
            dynamicScene = SceneManager.CreateScene(sceneName);

            var gameObject = new GameObject("TestLifetimeScope");
            gameObject.SetActive(false);
            SceneManager.MoveGameObjectToScene(gameObject, dynamicScene);

            var scope = gameObject.AddComponent<TestLifetimeScope>();
            scope.parentReference.Object = root;
            gameObject.SetActive(true);

            SceneManager.SetActiveScene(dynamicScene);
            return scope;
        }

        [UnityTest]
        public IEnumerator TryEnter_EntersStandaloneSceneWithResetContext() =>
            UniTask.ToCoroutine(async () =>
            {
                var scope = CreateStandaloneScene(DynamicSceneName);
                Assert.IsNotNull(
                    scope.Container,
                    "The standalone scope must have built its container before adoption."
                );

                var entered = await navigator.TryEnterLoadedSceneAsync();

                Assert.IsTrue(entered);
                var e = FindEvent(DynamicSceneName, TestSceneEventKind.Entered);
                Assert.IsTrue(e.HasValue, "Expected the adopted scene's entrypoint to be entered.");
                Assert.AreEqual(SceneTransitionMode.Reset, e.Value.Mode);
                Assert.IsNull(e.Value.FromScene);
                Assert.IsNull(e.Value.ParamValue);
                Assert.IsNull(e.Value.RestoredValue);

                Assert.AreEqual(Ref(DynamicSceneName), navigator.Current.ToString());
                Assert.AreEqual(1, navigator.Depth);
                Assert.IsFalse(navigator.CanGoBack);
                Assert.IsFalse(navigator.IsTransitioning);
            });

        [UnityTest]
        public IEnumerator TryEnter_ThenResetTo_ExitsAndUnloadsAdoptedScene() =>
            UniTask.ToCoroutine(async () =>
            {
                CreateStandaloneScene(DynamicSceneName);
                await navigator.TryEnterLoadedSceneAsync();
                TestSceneLifecycleRecorder.Clear();

                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                var exited = FindEvent(DynamicSceneName, TestSceneEventKind.Exited);
                Assert.IsTrue(
                    exited.HasValue,
                    "Expected the adopted scene to be exited by the ResetTo."
                );
                Assert.AreEqual(SceneTransitionMode.Reset, exited.Value.Mode);
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), exited.Value.ToScene);
                Assert.IsFalse(
                    dynamicScene.isLoaded,
                    "The adopted scene must be unloaded by the transition away."
                );
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), navigator.Current.ToString());
            });

        [UnityTest]
        public IEnumerator TryEnter_SampleScene_PushCapturesState_PopReloadsAndRestoresIt() =>
            UniTask.ToCoroutine(async () =>
            {
                await SceneManager
                    .LoadSceneAsync(SampleSceneName, LoadSceneMode.Additive)
                    .ToUniTask();
                var sampleScene = SceneManager.GetSceneByName(SampleSceneName);
                SceneManager.SetActiveScene(sampleScene);

                var entered = await navigator.TryEnterLoadedSceneAsync();
                Assert.IsTrue(entered);
                Assert.AreEqual(Ref(SampleScenePath), navigator.Current.ToString());
                var adopted = FindEvent(SampleSceneName, TestSceneEventKind.Entered);
                Assert.IsTrue(
                    adopted.HasValue,
                    "Expected the sample scene's entrypoint to be entered on adoption."
                );
                Assert.AreEqual(SceneTransitionMode.Reset, adopted.Value.Mode);

                TestSceneLifecycleRecorder.Clear();
                TestSceneLifecycleRecorder.NextCaptureValue = 7;

                await navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));

                var captured = FindEvent(SampleSceneName, TestSceneEventKind.Captured);
                Assert.IsTrue(
                    captured.HasValue,
                    "Expected the adopted scene to capture its state on Push."
                );
                Assert.AreEqual(7, captured.Value.CapturedValue);
                Assert.IsFalse(
                    sampleScene.isLoaded,
                    "The adopted scene must be unloaded by the Push."
                );

                TestSceneLifecycleRecorder.Clear();
                await navigator.PopAsync();

                // 取り込んだエントリの情報は Builtin(Assets/Scenes/SampleScene.unity) として導き出されているので、
                // Pop ではパスでシーンを読み直して、覚えておいた状態を渡し直します。
                Assert.IsTrue(SceneManager.GetSceneByName(SampleSceneName).isLoaded);
                var restored = FindEvent(SampleSceneName, TestSceneEventKind.Entered);
                Assert.IsTrue(
                    restored.HasValue,
                    "Expected the sample scene to be re-entered on Pop."
                );
                Assert.AreEqual(SceneTransitionMode.Back, restored.Value.Mode);
                Assert.AreEqual(7, restored.Value.RestoredValue);
                Assert.AreEqual(Ref(SampleScenePath), navigator.Current.ToString());
            });

        [UnityTest]
        public IEnumerator TryEnter_WithoutSceneScope_ReturnsFalse() =>
            UniTask.ToCoroutine(async () =>
            {
                dynamicScene = SceneManager.CreateScene(ScopelessSceneName);
                var gameObject = new GameObject("PlainObject");
                SceneManager.MoveGameObjectToScene(gameObject, dynamicScene);
                SceneManager.SetActiveScene(dynamicScene);

                var entered = await navigator.TryEnterLoadedSceneAsync();

                Assert.IsFalse(entered);
                Assert.IsNull(navigator.Current);
                Assert.AreEqual(0, navigator.Depth);
                Assert.IsEmpty(TestSceneLifecycleRecorder.Events);
            });

        [UnityTest]
        public IEnumerator TryEnter_AfterEntering_Throws() =>
            UniTask.ToCoroutine(async () =>
            {
                await navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                var threw = false;
                try
                {
                    await navigator.TryEnterLoadedSceneAsync();
                }
                catch (InvalidOperationException)
                {
                    threw = true;
                }

                Assert.IsTrue(
                    threw,
                    "Expected TryEnterLoadedSceneAsync to throw once a scene has been entered."
                );
                Assert.AreEqual(Ref(TestSceneNames.SceneAPath), navigator.Current.ToString());
            });
    }
}
