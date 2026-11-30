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
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference _sceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader _loader;
        FakeSceneEntrypoint _entryA;
        FakeSceneEntrypoint _entryB;
        SceneNavigator _navigator;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB).Register(_sceneC);
            _navigator = new SceneNavigator(_loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void TransitionState_IdleByDefault()
        {
            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.IsNull(_navigator.TransitioningLayer);
            Assert.AreEqual(0f, _navigator.TransitionProgress);
            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, _navigator.TransitionProgressState.Value);
        }

        [Test]
        public void TransitionState_DuringDeferredPush_ReportsLayerAndProgress()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.DeferLoad(_sceneB);

            var push = _navigator.PushAsync(_sceneB);

            Assert.IsTrue(_navigator.IsTransitioning);
            Assert.IsTrue(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(SceneLayer.Screen, _navigator.TransitioningLayer);
            Assert.AreEqual(
                0.5f,
                _navigator.TransitionProgress,
                "The fake reports 0.5 mid-load, and the navigator republishes it."
            );

            _loader.CompleteDeferredLoad(_sceneB);
            Run(push);

            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.IsNull(_navigator.TransitioningLayer);
            Assert.AreEqual(
                1f,
                _navigator.TransitionProgress,
                "Progress is held at 1 after a successful transition."
            );
            Assert.AreSame(_sceneB, _navigator.Current);
        }

        [Test]
        public void TransitionState_StreamYieldsCurrentThenChanges()
        {
            using var cts = new CancellationTokenSource();
            var enumerator = _navigator.IsTransitioningState.GetAsyncEnumerator(cts.Token);

            Assert.IsTrue(Run(enumerator.MoveNextAsync()));
            Assert.IsFalse(enumerator.Current, "The stream yields the current value first.");

            var moveToTrue = enumerator.MoveNextAsync();
            _loader.DeferLoad(_sceneA);
            var reset = _navigator.ResetToAsync(_sceneA);
            Assert.IsTrue(Run(moveToTrue));
            Assert.IsTrue(enumerator.Current);

            var moveToFalse = enumerator.MoveNextAsync();
            _loader.CompleteDeferredLoad(_sceneA);
            Run(reset);
            Assert.IsTrue(Run(moveToFalse));
            Assert.IsFalse(enumerator.Current);

            cts.Cancel();
            Run(enumerator.DisposeAsync());
        }

        [Test]
        public void TransitionState_WhenLoadFails_ResetsProgressAndEndsTransition()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.FailOnLoad(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.IsNull(_navigator.TransitioningLayer);
            Assert.AreEqual(0f, _navigator.TransitionProgress);
        }

        [Test]
        public void TransitionState_OverlayPush_ReportsOverlayLayer()
        {
            _loader.DeferLoad(_sceneB);

            var push = _navigator.PushAsync(SceneLayer.Overlay, _sceneB);

            Assert.IsTrue(_navigator.IsTransitioning);
            Assert.AreEqual(SceneLayer.Overlay, _navigator.TransitioningLayer);

            _loader.CompleteDeferredLoad(_sceneB);
            Run(push);

            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.IsNull(_navigator.TransitioningLayer);
        }

        [Test]
        public void TryPop_WithSingleEntry_ReturnsFalseWithoutThrowing()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            var popped = Run(_navigator.TryPopAsync());

            Assert.IsFalse(popped);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryPop_WithPreviousScene_ReturnsTrueAndGoesBack()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            var popped = Run(_navigator.TryPopAsync());

            Assert.IsTrue(popped);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryPop_OnLayer_ReturnsFalseWhenLayerHasNoPrevious()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));

            var popped = Run(_navigator.TryPopAsync(SceneLayer.Overlay));

            Assert.IsFalse(popped);
            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void ClearHistoryAsync_OnScreen_KeepsTopAndDropsHistory()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.ClearHistoryAsync());

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.IsFalse(_navigator.CanGoBack);
            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(
                0,
                _entryB.ExitContexts.Count,
                "The surviving top entry is not exited."
            );
        }

        [Test]
        public void Push_WhenCancelledDuringLoad_OrphanedLoadIsUnloadedAndGateReleased()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.DeferLoad(_sceneB);
            using var cts = new CancellationTokenSource();

            var push = _navigator.PushAsync(_sceneB, cts.Token);
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() => Run(push));
            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.AreEqual(0f, _navigator.TransitionProgress);

            // 中のロードは止められません。裏で最後まで終わって、残った唯一の持ち主である
            // Navigator が、漏らさずにアンロードします。
            _loader.CompleteDeferredLoad(_sceneB);

            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "The orphaned load must be unloaded by the navigator's cleanup."
            );
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);

            Run(_navigator.PushAsync(_sceneC));
            Assert.AreEqual(2, _navigator.Depth);
        }
    }
}
