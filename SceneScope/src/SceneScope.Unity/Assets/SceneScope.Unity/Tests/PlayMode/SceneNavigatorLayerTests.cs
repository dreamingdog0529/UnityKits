using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using SceneScope.TestFixtures;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using VContainer.Unity;

namespace SceneScope.Tests
{
    /// <summary>
    /// レイヤー付きスタックの仕組み（<see cref="SceneLayer"/> / <see cref="PushBehavior"/> /
    /// <see cref="LayerPolicy"/>）の追加の動きを確認する PlayMode テストです。既存のテストを
    /// 変えずに済むよう、<see cref="SceneNavigatorTests"/>（Screen レイヤーの単一レイヤーの
    /// 動き）とは別ファイルにしてあります。SetUp / TearDown の用意は
    /// <see cref="SceneNavigatorTests"/> と同じ形です。
    /// </summary>
    public class SceneNavigatorLayerTests
    {
        LifetimeScope _root;
        SceneNavigator _navigator;

        [UnitySetUp]
        public IEnumerator SetUp() =>
            UniTask.ToCoroutine(async () =>
            {
                TestLifecycleRecorder.Clear();
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneA);
                await ForceUnloadIfLoadedAsync(TestSceneNames.SceneB);
                await ForceUnloadIfLoadedAsync(TestSceneNames.AddressableScene);

                _root = LifetimeScope.Create(_ => { }, "SceneNavigatorLayerTests.Root");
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

        static bool HasStartedEvent(string sceneName)
        {
            foreach (var e in TestLifecycleRecorder.Events)
            {
                if (e.SceneName == sceneName && e.Kind == TestLifecycleEventKind.Started)
                {
                    return true;
                }
            }
            return false;
        }

        [UnityTest]
        public IEnumerator OverlayPush_DoesNotUnloadScreenOrLowerOverlayEntries() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );

                Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded,
                    "Push onto Overlay should not affect the Screen layer."
                );

                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );

                Assert.AreEqual(2, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded,
                    "Overlay uses the Stack policy, so pushing on top should not unload the entry below."
                );
                Assert.IsTrue(SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded);
            });

        [UnityTest]
        public IEnumerator OverlayPop_ReusesLowerEntryWithoutReloadingAndPreservesOutgoing() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );
                TestLifecycleRecorder.Clear();

                await _navigator.PopAsync(SceneLayer.Overlay);

                Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.AreEqual(
                    TestSceneNames.AddressableScene,
                    SceneManager.GetActiveScene().name
                );
                Assert.IsFalse(
                    HasStartedEvent(TestSceneNames.AddressableScene),
                    "The lower entry is already loaded under the Stack policy, so Pop should not reload it (no repeated Started)."
                );
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded,
                    "Overlay's PreserveOnPopDefault is true, so the entry removed by Pop should not be unloaded either."
                );
            });

        // 観点3：レイヤーをまたいだ直列化（最優先の再発防止テストです。違うレイヤーへの
        // 同時の要求も、単一のゲートで順番に並びます）。
        [UnityTest]
        public IEnumerator ConcurrentPushAcrossLayers_SerializesAndBothSucceed() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                var screenPush = _navigator.PushAsync(
                    SceneLayer.Screen,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );
                var overlayPush = _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );

                await UniTask.WhenAll(screenPush, overlayPush);

                Assert.AreEqual(2, _navigator.Layer(SceneLayer.Screen).Depth);
                Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.IsTrue(SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded);
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded
                );
                Assert.IsFalse(
                    SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded,
                    "The Screen layer's Replace policy should have unloaded A."
                );
            });

        [UnityTest]
        public IEnumerator PushAsync_WhenCancelled_CleansUpOrphanedLoadAndReleasesGate() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                using var cts = new CancellationTokenSource();
                var pushTask = _navigator.PushAsync(
                    new BuiltinSceneReference(TestSceneNames.SceneBPath),
                    cts.Token
                );
                cts.Cancel();

                Assert.CatchAsync<OperationCanceledException>(async () => await pushTask);

                // ゲートを手放す役目は、裏の後片付けタスクへ渡っています。次の呼び出しがうまく
                // 完了すること自体が、ゲートが正しく手放された証拠です（そうでなければここで
                // 止まってしまいます）。
                await _navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));

                Assert.IsFalse(
                    SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded,
                    "If a cancelled load completes in the background, cleanup should automatically unload it."
                );
            });

        [UnityTest]
        public IEnumerator PushAsync_WhenLoadFails_StackUnchangedAndGateReleased() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                var depthBefore = _navigator.Depth;

                // Build Settings に登録されていないパスは、ロードを始める前に
                // SceneLoadException で失敗します（Unity のコンソールエラーは出ません）。
                Assert.CatchAsync<SceneLoadException>(async () =>
                    await _navigator.PushAsync(
                        new BuiltinSceneReference(
                            "Assets/Tests/Scenes/SceneScopeTests_NonExistentScene.unity"
                        )
                    )
                );

                Assert.AreEqual(
                    depthBefore,
                    _navigator.Depth,
                    "The stack should be unchanged when a load fails."
                );
                Assert.AreEqual(TestSceneNames.SceneA, SceneManager.GetActiveScene().name);

                await _navigator.PushAsync(new BuiltinSceneReference(TestSceneNames.SceneBPath));
                Assert.AreEqual(2, _navigator.Depth);
            });

        [UnityTest]
        public IEnumerator RegisterLayer_CustomLayerWorksIndependentlyOfBuiltinLayers() =>
            UniTask.ToCoroutine(async () =>
            {
                var modalLayer = new SceneLayer("Modal");
                _navigator.RegisterLayer(
                    modalLayer,
                    new LayerPolicy(PushBehavior.Replace, preserveOnPopDefault: false)
                );

                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(
                    modalLayer,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );

                Assert.AreEqual(1, _navigator.Layer(modalLayer).Depth);
                Assert.AreEqual(
                    1,
                    _navigator.Depth,
                    "A custom layer should have a stack independent of the Screen layer."
                );
                Assert.IsTrue(SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded);

                Assert.Throws<InvalidOperationException>(() =>
                    _navigator.RegisterLayer(
                        SceneLayer.Screen,
                        new LayerPolicy(PushBehavior.Replace, preserveOnPopDefault: false)
                    )
                );
            });

        [UnityTest]
        public IEnumerator BackInput_ClosesSingleOverlayLayer_PreservesScene_AndScreenBecomesActive() =>
            UniTask.ToCoroutine(async () =>
            {
                TestSceneLifecycleRecorder.Clear();
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );
                Assert.AreEqual(
                    TestSceneNames.AddressableScene,
                    SceneManager.GetActiveScene().name
                );

                var handled = await _navigator.HandleBackInputAsync();

                Assert.IsTrue(handled);
                Assert.AreEqual(0, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.AreEqual(1, _navigator.Depth);
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded,
                    "Overlay preserves on pop by default, so the closed layer's scene stays loaded."
                );
                Assert.AreEqual(
                    TestSceneNames.SceneA,
                    SceneManager.GetActiveScene().name,
                    "The active scene falls back to the Screen scene when the Overlay layer closes."
                );
            });

        [UnityTest]
        public IEnumerator ResetToAsync_OnOverlay_RetiresOverlayEntriesAndLeavesScreenUntouched() =>
            UniTask.ToCoroutine(async () =>
            {
                await _navigator.ResetToAsync(new BuiltinSceneReference(TestSceneNames.SceneAPath));
                await _navigator.PushAsync(
                    SceneLayer.Overlay,
                    new BuiltinSceneReference(TestSceneNames.SceneBPath)
                );

                await _navigator.ResetToAsync(
                    SceneLayer.Overlay,
                    new AddressableSceneReference(TestSceneNames.AddressableSceneAddress)
                );

                Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
                Assert.AreEqual(
                    "Addressable(" + TestSceneNames.AddressableSceneAddress + ")",
                    _navigator.Layer(SceneLayer.Overlay).Current.ToString()
                );
                Assert.IsFalse(
                    SceneManager.GetSceneByName(TestSceneNames.SceneB).isLoaded,
                    "ResetTo retires the layer's previously loaded entries."
                );
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.AddressableScene).isLoaded
                );
                Assert.IsTrue(
                    SceneManager.GetSceneByName(TestSceneNames.SceneA).isLoaded,
                    "The Screen layer is untouched by an Overlay reset."
                );
                Assert.AreEqual(
                    TestSceneNames.AddressableScene,
                    SceneManager.GetActiveScene().name
                );
            });
    }
}
