using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// ロードを遅らせることで、遷移の途中の Navigator を観察したり、進行中のロードを
    /// 決まった形でキャンセルしたりできます。それ以外の偽物の操作は全部同期的に
    /// 終わるので、<see cref="UniTask.GetAwaiter"/> で待つと各遷移がその場で最後まで
    /// 走ります。
    /// </summary>
    public class SceneNavigatorTransitionTests
    {
        static readonly SceneReference SceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference SceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference SceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader loader;
        FakeSceneEntrypoint entryA;
        FakeSceneEntrypoint entryB;
        SceneNavigator navigator;

        [SetUp]
        public void SetUp()
        {
            loader = new FakeSceneLoader();
            entryA = new FakeSceneEntrypoint();
            entryB = new FakeSceneEntrypoint();
            loader.Register(SceneA, entryA).Register(SceneB, entryB).Register(SceneC);
            navigator = new SceneNavigator(loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void TransitionState_IdleByDefault()
        {
            Assert.IsFalse(navigator.IsTransitioning);
            Assert.IsNull(navigator.TransitioningLayer);
            Assert.AreEqual(0f, navigator.TransitionProgress);
            Assert.IsFalse(navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, navigator.TransitionProgressState.Value);
        }

        [Test]
        public void TransitionState_DuringDeferredPush_ReportsLayerAndProgress()
        {
            Run(navigator.ResetToAsync(SceneA));
            loader.DeferLoad(SceneB);

            var push = navigator.PushAsync(SceneB);

            Assert.IsTrue(navigator.IsTransitioning);
            Assert.IsTrue(navigator.IsTransitioningState.Value);
            Assert.AreEqual(SceneLayer.Screen, navigator.TransitioningLayer);
            Assert.AreEqual(
                0.5f,
                navigator.TransitionProgress,
                "The fake reports 0.5 mid-load, and the navigator republishes it."
            );

            loader.CompleteDeferredLoad(SceneB);
            Run(push);

            Assert.IsFalse(navigator.IsTransitioning);
            Assert.IsNull(navigator.TransitioningLayer);
            Assert.AreEqual(
                1f,
                navigator.TransitionProgress,
                "Progress is held at 1 after a successful transition."
            );
            Assert.AreSame(SceneB, navigator.Current);
        }

        [Test]
        public void TransitionState_StreamYieldsCurrentThenChanges()
        {
            using var cts = new CancellationTokenSource();
            var enumerator = navigator.IsTransitioningState.GetAsyncEnumerator(cts.Token);

            Assert.IsTrue(Run(enumerator.MoveNextAsync()));
            Assert.IsFalse(enumerator.Current, "The stream yields the current value first.");

            var moveToTrue = enumerator.MoveNextAsync();
            loader.DeferLoad(SceneA);
            var reset = navigator.ResetToAsync(SceneA);
            Assert.IsTrue(Run(moveToTrue));
            Assert.IsTrue(enumerator.Current);

            var moveToFalse = enumerator.MoveNextAsync();
            loader.CompleteDeferredLoad(SceneA);
            Run(reset);
            Assert.IsTrue(Run(moveToFalse));
            Assert.IsFalse(enumerator.Current);

            cts.Cancel();
            Run(enumerator.DisposeAsync());
        }

        [Test]
        public void TransitionState_WhenLoadFails_ResetsProgressAndEndsTransition()
        {
            Run(navigator.ResetToAsync(SceneA));
            loader.FailOnLoad(SceneB);

            Assert.Throws<SceneLoadException>(() => Run(navigator.PushAsync(SceneB)));

            Assert.IsFalse(navigator.IsTransitioning);
            Assert.IsNull(navigator.TransitioningLayer);
            Assert.AreEqual(0f, navigator.TransitionProgress);
        }

        [Test]
        public void TransitionState_OverlayPush_ReportsOverlayLayer()
        {
            loader.DeferLoad(SceneB);

            var push = navigator.PushAsync(SceneLayer.Overlay, SceneB);

            Assert.IsTrue(navigator.IsTransitioning);
            Assert.AreEqual(SceneLayer.Overlay, navigator.TransitioningLayer);

            loader.CompleteDeferredLoad(SceneB);
            Run(push);

            Assert.IsFalse(navigator.IsTransitioning);
            Assert.IsNull(navigator.TransitioningLayer);
        }

        [Test]
        public void TryPop_WithSingleEntry_ReturnsFalseWithoutThrowing()
        {
            Run(navigator.ResetToAsync(SceneA));

            var popped = Run(navigator.TryPopAsync());

            Assert.IsFalse(popped);
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
        }

        [Test]
        public void TryPop_WithPreviousScene_ReturnsTrueAndGoesBack()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            var popped = Run(navigator.TryPopAsync());

            Assert.IsTrue(popped);
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
        }

        [Test]
        public void TryPop_OnLayer_ReturnsFalseWhenLayerHasNoPrevious()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));

            var popped = Run(navigator.TryPopAsync(SceneLayer.Overlay));

            Assert.IsFalse(popped);
            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void ClearHistoryAsync_OnScreen_KeepsTopAndDropsHistory()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            Run(navigator.ClearHistoryAsync());

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneB, navigator.Current);
            Assert.IsFalse(navigator.CanGoBack);
            Assert.NotNull(loader.FindLoaded(SceneB));
            Assert.AreEqual(0, entryB.ExitContexts.Count, "The surviving top entry is not exited.");
        }

        [Test]
        public void Push_WhenCancelledDuringLoad_OrphanedLoadIsUnloadedAndGateReleased()
        {
            Run(navigator.ResetToAsync(SceneA));
            loader.DeferLoad(SceneB);
            using var cts = new CancellationTokenSource();

            var push = navigator.PushAsync(SceneB, cts.Token);
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() => Run(push));
            Assert.IsFalse(navigator.IsTransitioning);
            Assert.AreEqual(0f, navigator.TransitionProgress);

            // 中のロードは止められません。裏で最後まで終わって、残った唯一の持ち主である
            // Navigator が、漏らさずにアンロードします。
            loader.CompleteDeferredLoad(SceneB);

            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "The orphaned load must be unloaded by the navigator's cleanup."
            );
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);

            Run(navigator.PushAsync(SceneC));
            Assert.AreEqual(2, navigator.Depth);
        }
    }
}
