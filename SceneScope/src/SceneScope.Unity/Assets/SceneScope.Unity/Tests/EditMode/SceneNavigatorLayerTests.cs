using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorLayerTests
    {
        static readonly SceneReference SceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference SceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference SceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader loader;
        FakeSceneEntrypoint entryA;
        FakeSceneEntrypoint entryB;
        FakeSceneEntrypoint entryC;
        SceneNavigator navigator;

        [SetUp]
        public void SetUp()
        {
            loader = new FakeSceneLoader();
            entryA = new FakeSceneEntrypoint();
            entryB = new FakeSceneEntrypoint();
            entryC = new FakeSceneEntrypoint();
            loader.Register(SceneA, entryA).Register(SceneB, entryB).Register(SceneC, entryC);
            navigator = new SceneNavigator(loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void OverlayPush_KeepsScreenAndLowerOverlayEntriesLoaded()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(
                loader.FindLoaded(SceneA),
                "Pushing onto Overlay must not unload the Screen scene."
            );
            Assert.AreEqual(
                0,
                entryA.ExitContexts.Count,
                "Pushing onto Overlay must not exit the Screen scene."
            );

            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));

            Assert.AreEqual(2, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(
                loader.FindLoaded(SceneB),
                "Overlay uses the Stack policy, so the entry below stays loaded."
            );
            Assert.AreEqual(0, entryB.ExitContexts.Count);
            Assert.AreEqual(1, navigator.Depth, "The Screen layer is untouched by Overlay pushes.");
        }

        [Test]
        public void OverlayPop_ReusesLowerEntryWithoutReload_AndPreservesOutgoing()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            Run(navigator.PopAsync(SceneLayer.Overlay));

            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(
                1,
                loader.LoadCounts[SceneA],
                "The lower entry stayed loaded under the Stack policy, so Pop must not reload it."
            );

            // 下のエントリにはそのまま入り直します。そのエントリの状態は覚えられたことが
            // ないので、復元状態は null です（Screen レイヤーの作り直し方式とは違います）。
            var context = entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.IsNull(context.RestoredState);
            Assert.AreEqual(0, entryA.CaptureCount);

            Assert.AreEqual(1, entryB.ExitContexts.Count);
            Assert.NotNull(
                loader.FindLoaded(SceneB),
                "Overlay's PreserveOnPopDefault is true, so the popped entry is not unloaded."
            );
        }

        [Test]
        public void ScreenCaptureRestore_WhileOverlayOpen_LeavesOverlayUntouched()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));
            entryA.StateToCapture = new FakeSceneState { Value = 7 };

            Run(navigator.PushAsync(SceneB));
            Run(navigator.PopAsync());

            var context = entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.AreEqual(7, context.RestoredState?.Value);

            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(loader.FindLoaded(SceneC));
            Assert.AreEqual(0, entryC.ExitContexts.Count);
            Assert.AreEqual(1, entryC.EnterContexts.Count);
        }

        [Test]
        public void CustomLayer_ReplacePolicy_CapturesOnPushAndRestoresOnPop()
        {
            var layer = new SceneLayer("ReplaceModal");
            navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Replace, preserveOnPopDefault: false)
            );

            Run(navigator.PushAsync(layer, SceneA));
            entryA.StateToCapture = new FakeSceneState { Value = 3 };
            Run(navigator.PushAsync(layer, SceneB));

            Assert.AreEqual(1, entryA.CaptureCount);
            Assert.IsNull(
                loader.FindLoaded(SceneA),
                "A Replace-policy layer unloads the previous scene on Push."
            );

            Run(navigator.PopAsync(layer));

            Assert.AreEqual(2, loader.LoadCounts[SceneA]);
            Assert.AreEqual(3, entryA.EnterContexts[^1].RestoredState?.Value);
            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "This layer does not preserve on pop, so the popped scene is unloaded."
            );
        }

        [Test]
        public void CustomLayer_StackPolicyWithoutPreserve_PopUnloadsOutgoing()
        {
            var layer = new SceneLayer("StackTemp");
            navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );

            Run(navigator.PushAsync(layer, SceneA));
            Run(navigator.PushAsync(layer, SceneB));
            Assert.NotNull(
                loader.FindLoaded(SceneA),
                "Under the Stack policy the lower entry stays loaded."
            );
            Assert.AreEqual(0, entryA.ExitContexts.Count);

            Run(navigator.PopAsync(layer));

            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "PreserveOnPopDefault is false, so the popped entry is unloaded even on a Stack layer."
            );
            Assert.AreEqual(
                1,
                loader.LoadCounts[SceneA],
                "The lower entry is reused without reloading."
            );
            Assert.IsNull(entryA.EnterContexts[^1].RestoredState);
        }

        [Test]
        public void OverlayPush_WithParam_DeliversParamToEntrypoint()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB, "overlay-param"));

            Assert.AreEqual("overlay-param", entryB.EnterContexts[0].Param);
            Assert.AreEqual(SceneTransitionMode.Push, entryB.EnterContexts[0].Mode);
        }

        [Test]
        public void ResetTo_OnOverlay_UnloadsEveryOverlayEntry()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));

            Run(navigator.ResetToAsync(SceneLayer.Overlay, SceneA));

            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreSame(SceneA, navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(2, loader.Loaded.Count);
            Assert.IsNull(loader.FindLoaded(SceneB));
            Assert.IsNull(loader.FindLoaded(SceneC));
            Assert.AreEqual(1, entryB.ExitContexts.Count);
            Assert.AreEqual(1, entryC.ExitContexts.Count);
            Assert.NotNull(
                loader.FindLoaded(SceneA),
                "The Screen layer is untouched by an Overlay reset."
            );
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void ClearHistoryAsync_OnStackLayer_ExitsAndUnloadsDroppedEntries()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            Run(navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreSame(SceneB, navigator.Layer(SceneLayer.Overlay).Current);
            Assert.IsNull(
                loader.FindLoaded(SceneA),
                "A dropped entry that was loaded is exited and unloaded, never left loaded outside the navigator's tracking."
            );
            Assert.AreEqual(1, entryA.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Reset, entryA.ExitContexts[0].Mode);
            Assert.AreSame(SceneB, entryA.ExitContexts[0].To);
            Assert.NotNull(loader.FindLoaded(SceneB), "The surviving top entry stays loaded.");
            Assert.AreEqual(0, entryB.ExitContexts.Count, "The surviving top entry is not exited.");
        }

        [Test]
        public void BackInput_FrontmostEntrypointConsumes_NothingPops()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            entryB.BackInputToReturn = BackInputResult.Consumed;

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreEqual(0, entryB.ExitContexts.Count);
        }

        [Test]
        public void BackInput_OverlayStack_GoBack_PopsOverlayOnly()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(
                1,
                navigator.Layer(SceneLayer.Overlay).Depth,
                "Back input is routed to the frontmost (Overlay) layer."
            );
            Assert.AreSame(SceneB, navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(
                1,
                navigator.Depth,
                "The Screen layer is not popped while an Overlay scene is in front."
            );
            Assert.AreEqual(0, entryA.ExitContexts.Count);
        }

        [Test]
        public void BackInput_SingleOverlayEntry_ClosesLayerAndPreservesScene()
        {
            Run(navigator.ResetToAsync(SceneA));
            var screenHandle = loader.FindLoaded(SceneA);
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(
                0,
                navigator.Layer(SceneLayer.Overlay).Depth,
                "A single-entry non-Screen layer is closed by back input."
            );
            Assert.AreEqual(1, entryB.ExitContexts.Count);
            Assert.NotNull(
                loader.FindLoaded(SceneB),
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
            navigator.RegisterLayer(
                layer,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );
            Run(navigator.PushAsync(layer, SceneA));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(0, navigator.Layer(layer).Depth);
            Assert.IsNull(
                loader.FindLoaded(SceneA),
                "This layer does not preserve on pop, so closing it unloads its scene."
            );
        }

        [Test]
        public void BackInput_ScreenStack_GoBack_PopsScreen()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsTrue(handled);
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
        }

        [Test]
        public void BackInput_SingleScreenScene_ReturnsFalse()
        {
            Run(navigator.ResetToAsync(SceneA));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsFalse(
                handled,
                "The Screen layer's only scene did not consume the input, so the caller decides (e.g. quit dialog)."
            );
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreEqual(0, entryA.ExitContexts.Count);
        }

        [Test]
        public void BackInput_WithNoScenes_ReturnsFalse()
        {
            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsFalse(handled);
        }

        [Test]
        public void BackInput_SceneWithoutEntrypoint_SingleScreen_ReturnsFalse()
        {
            var noEntryScene = new BuiltinSceneReference("FakeNoEntry");
            loader.Register(noEntryScene);
            Run(navigator.ResetToAsync(noEntryScene));

            var handled = Run(navigator.HandleBackInputAsync());

            Assert.IsFalse(handled);
            Assert.AreEqual(1, navigator.Depth);
        }
    }
}
