using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorLayerTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference _sceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader _loader;
        FakeSceneEntrypoint _entryA;
        FakeSceneEntrypoint _entryB;
        FakeSceneEntrypoint _entryC;
        SceneNavigator _navigator;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _entryC = new FakeSceneEntrypoint();
            _loader
                .Register(_sceneA, _entryA)
                .Register(_sceneB, _entryB)
                .Register(_sceneC, _entryC);
            _navigator = new SceneNavigator(_loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void OverlayPush_KeepsScreenAndLowerOverlayEntriesLoaded()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(
                _loader.FindLoaded(_sceneA),
                "Pushing onto Overlay must not unload the Screen scene."
            );
            Assert.AreEqual(
                0,
                _entryA.ExitContexts.Count,
                "Pushing onto Overlay must not exit the Screen scene."
            );

            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));

            Assert.AreEqual(2, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(
                _loader.FindLoaded(_sceneB),
                "Overlay uses the Stack policy, so the entry below stays loaded."
            );
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
            Assert.AreEqual(
                1,
                _navigator.Depth,
                "The Screen layer is untouched by Overlay pushes."
            );
        }

        [Test]
        public void OverlayPop_ReusesLowerEntryWithoutReload_AndPreservesOutgoing()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            Run(_navigator.PopAsync(SceneLayer.Overlay));

            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(
                1,
                _loader.LoadCounts[_sceneA],
                "The lower entry stayed loaded under the Stack policy, so Pop must not reload it."
            );

            // 下のエントリにはそのまま入り直します。そのエントリの状態は覚えられたことが
            // ないので、復元状態は null です（Screen レイヤーの作り直し方式とは違います）。
            var context = _entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.IsNull(context.RestoredState);
            Assert.AreEqual(0, _entryA.CaptureCount);

            Assert.AreEqual(1, _entryB.ExitContexts.Count);
            Assert.NotNull(
                _loader.FindLoaded(_sceneB),
                "Overlay's PreserveOnPopDefault is true, so the popped entry is not unloaded."
            );
        }

        [Test]
        public void ScreenCaptureRestore_WhileOverlayOpen_LeavesOverlayUntouched()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));
            _entryA.StateToCapture = new FakeSceneState { Value = 7 };

            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PopAsync());

            var context = _entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.AreEqual(7, context.RestoredState?.Value);

            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(_loader.FindLoaded(_sceneC));
            Assert.AreEqual(0, _entryC.ExitContexts.Count);
            Assert.AreEqual(1, _entryC.EnterContexts.Count);
        }

        [Test]
        public void CustomLayer_ReplacePolicy_CapturesOnPushAndRestoresOnPop()
        {
            var layer = new SceneLayer("ReplaceModal");
            _navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Replace, preserveOnPopDefault: false)
            );

            Run(_navigator.PushAsync(layer, _sceneA));
            _entryA.StateToCapture = new FakeSceneState { Value = 3 };
            Run(_navigator.PushAsync(layer, _sceneB));

            Assert.AreEqual(1, _entryA.CaptureCount);
            Assert.IsNull(
                _loader.FindLoaded(_sceneA),
                "A Replace-policy layer unloads the previous scene on Push."
            );

            Run(_navigator.PopAsync(layer));

            Assert.AreEqual(2, _loader.LoadCounts[_sceneA]);
            Assert.AreEqual(3, _entryA.EnterContexts[^1].RestoredState?.Value);
            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "This layer does not preserve on pop, so the popped scene is unloaded."
            );
        }

        [Test]
        public void CustomLayer_StackPolicyWithoutPreserve_PopUnloadsOutgoing()
        {
            var layer = new SceneLayer("StackTemp");
            _navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );

            Run(_navigator.PushAsync(layer, _sceneA));
            Run(_navigator.PushAsync(layer, _sceneB));
            Assert.NotNull(
                _loader.FindLoaded(_sceneA),
                "Under the Stack policy the lower entry stays loaded."
            );
            Assert.AreEqual(0, _entryA.ExitContexts.Count);

            Run(_navigator.PopAsync(layer));

            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "PreserveOnPopDefault is false, so the popped entry is unloaded even on a Stack layer."
            );
            Assert.AreEqual(
                1,
                _loader.LoadCounts[_sceneA],
                "The lower entry is reused without reloading."
            );
            Assert.IsNull(_entryA.EnterContexts[^1].RestoredState);
        }

        [Test]
        public void OverlayPush_WithParam_DeliversParamToEntrypoint()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB, "overlay-param"));

            Assert.AreEqual("overlay-param", _entryB.EnterContexts[0].Param);
            Assert.AreEqual(SceneTransitionMode.Push, _entryB.EnterContexts[0].Mode);
        }

        [Test]
        public void ResetTo_OnOverlay_UnloadsEveryOverlayEntry()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));

            Run(_navigator.ResetToAsync(SceneLayer.Overlay, _sceneA));

            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreSame(_sceneA, _navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(2, _loader.Loaded.Count);
            Assert.IsNull(_loader.FindLoaded(_sceneB));
            Assert.IsNull(_loader.FindLoaded(_sceneC));
            Assert.AreEqual(1, _entryB.ExitContexts.Count);
            Assert.AreEqual(1, _entryC.ExitContexts.Count);
            Assert.NotNull(
                _loader.FindLoaded(_sceneA),
                "The Screen layer is untouched by an Overlay reset."
            );
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void ClearHistoryAsync_OnStackLayer_ExitsAndUnloadsDroppedEntries()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            Run(_navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreSame(_sceneB, _navigator.Layer(SceneLayer.Overlay).Current);
            Assert.IsNull(
                _loader.FindLoaded(_sceneA),
                "A dropped entry that was loaded is exited and unloaded, never left loaded outside the navigator's tracking."
            );
            Assert.AreEqual(1, _entryA.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Reset, _entryA.ExitContexts[0].Mode);
            Assert.AreSame(_sceneB, _entryA.ExitContexts[0].To);
            Assert.NotNull(_loader.FindLoaded(_sceneB), "The surviving top entry stays loaded.");
            Assert.AreEqual(
                0,
                _entryB.ExitContexts.Count,
                "The surviving top entry is not exited."
            );
        }

        [Test]
        public void BackInput_FrontmostEntrypointConsumes_NothingPops()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            _entryB.BackInputToReturn = BackInputResult.Consumed;

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
        }

        [Test]
        public void BackInput_OverlayStack_GoBack_PopsOverlayOnly()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(
                1,
                _navigator.Layer(SceneLayer.Overlay).Depth,
                "Back input is routed to the frontmost (Overlay) layer."
            );
            Assert.AreSame(_sceneB, _navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(
                1,
                _navigator.Depth,
                "The Screen layer is not popped while an Overlay scene is in front."
            );
            Assert.AreEqual(0, _entryA.ExitContexts.Count);
        }

        [Test]
        public void BackInput_SingleOverlayEntry_ClosesLayerAndPreservesScene()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            var screenHandle = _loader.FindLoaded(_sceneA);
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(
                0,
                _navigator.Layer(SceneLayer.Overlay).Depth,
                "A single-entry non-Screen layer is closed by back input."
            );
            Assert.AreEqual(1, _entryB.ExitContexts.Count);
            Assert.NotNull(
                _loader.FindLoaded(_sceneB),
                "Overlay preserves on pop by default, so the closed layer's scene stays loaded (untracked)."
            );
            Assert.AreEqual(
                2,
                screenHandle.ActivationCount,
                "The active scene falls back to the Screen scene when the Overlay layer closes."
            );
        }

        [Test]
        public void BackInput_SingleEntryOnNonPreservingLayer_ClosesAndUnloads()
        {
            var layer = new SceneLayer("Temp");
            _navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );
            Run(_navigator.PushAsync(layer, _sceneA));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(0, _navigator.Layer(layer).Depth);
            Assert.IsNull(
                _loader.FindLoaded(_sceneA),
                "This layer does not preserve on pop, so closing it unloads its scene."
            );
        }

        [Test]
        public void BackInput_ScreenStack_GoBack_PopsScreen()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void BackInput_SingleScreenScene_ReturnsFalse()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsFalse(
                handled,
                "The Screen layer's only scene did not consume the input, so the caller decides (e.g. quit dialog)."
            );
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(0, _entryA.ExitContexts.Count);
        }

        [Test]
        public void BackInput_WithNoScenes_ReturnsFalse()
        {
            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsFalse(handled);
        }

        [Test]
        public void BackInput_SceneWithoutEntrypoint_SingleScreen_ReturnsFalse()
        {
            var noEntryScene = new BuiltinSceneReference("FakeNoEntry");
            _loader.Register(noEntryScene);
            Run(_navigator.ResetToAsync(noEntryScene));

            var handled = Run(_navigator.HandleBackInputAsync());

            Assert.IsFalse(handled);
            Assert.AreEqual(1, _navigator.Depth);
        }
    }
}
