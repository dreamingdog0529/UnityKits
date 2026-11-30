using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// 2026-11-29 のレビュー指摘（I1・I2・I4・I5・M1）の回帰テストです。
    /// </summary>
    public class SceneNavigatorReviewRegressionTests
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

        // I1: ライフサイクルコールバックの中からの遷移は、デッドロックではなく明示的な例外にする。
        [Test]
        public void Push_FromWithinEnterCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(navigator.ResetToAsync(SceneA));

            Exception inner = null;
            entryB.EnterHook = async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await navigator.PushAsync(SceneC, timeout.Token);
                }
                catch (Exception ex)
                {
                    inner = ex;
                }
            };

            Run(navigator.PushAsync(SceneB));

            Assert.IsInstanceOf<InvalidOperationException>(
                inner,
                "A transition requested from inside a lifecycle callback must fail explicitly, not wait on the gate forever."
            );
            Assert.AreSame(SceneB, navigator.Current);
            Assert.AreEqual(2, navigator.Depth);
        }

        [Test]
        public void Pop_FromWithinExitCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(navigator.ResetToAsync(SceneA));

            Exception inner = null;
            entryA.ExitHook = async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await navigator.PopAsync(timeout.Token);
                }
                catch (Exception ex)
                {
                    inner = ex;
                }
            };

            Run(navigator.PushAsync(SceneB));

            Assert.IsInstanceOf<InvalidOperationException>(inner);
            Assert.AreSame(SceneB, navigator.Current);
        }

        // I2: 戻る入力が並行しても、フォールバックで戻るのは1回だけ。
        [Test]
        public void HandleBackInput_ConcurrentCalls_PopOnlyOnce()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));

            var source = new UniTaskCompletionSource<BackInputResult>();
            entryC.BackInputHook = () => source.Task;

            var first = navigator.HandleBackInputAsync();
            var second = navigator.HandleBackInputAsync();
            source.TrySetResult(BackInputResult.GoBack);

            Assert.IsTrue(Run(first));
            Assert.IsTrue(
                Run(second),
                "The second call's target was already popped by the first call, so the press counts as handled."
            );
            Assert.AreEqual(
                1,
                navigator.Layer(SceneLayer.Overlay).Depth,
                "Two concurrent back inputs must not pop two entries."
            );
            Assert.AreSame(SceneB, navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(1, entryC.ExitContexts.Count);
            Assert.AreEqual(0, entryB.ExitContexts.Count);
        }

        // I4: Pop の戻り先のエントリポイント解決が例外を投げても、ゲートと遷移状態は解放される。
        [Test]
        public void Pop_WhenTargetEntrypointResolutionThrows_GateIsReleasedAndHandleKept()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));
            loader.ThrowEntrypointOnNextLoad(SceneA);

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PopAsync()));

            Assert.IsFalse(navigator.IsTransitioning);
            Assert.AreEqual(2, navigator.Depth);
            Assert.AreSame(SceneB, navigator.Current);

            Assert.IsTrue(
                Run(navigator.TryPopAsync()),
                "The gate must be free and the loaded target handle must be kept for a retry."
            );
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
        }

        // I5: アンロード失敗時にハンドルを失わず、あとで再試行できる。
        [Test]
        public void Pop_WhenOutgoingUnloadFails_SceneStaysTrackedAndLaterCleanupRetries()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));
            loader.FailOnUnload(SceneB);

            Assert.Throws<SceneLoadException>(() => Run(navigator.PopAsync()));

            Assert.NotNull(
                loader.FindLoaded(SceneB),
                "A scene whose unload failed must stay tracked."
            );
            Assert.AreSame(SceneA, navigator.Current);

            loader.ClearUnloadFailure(SceneB);
            Run(navigator.ResetToAsync(SceneC));

            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "A later ResetTo retries the unload of the tracked scene."
            );
        }

        [Test]
        public void ClearHistory_WhenPreservedUnloadFails_EntryStaysTrackedAndRetrySucceeds()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneC));
            Run(navigator.PopAsync(SceneLayer.Overlay));
            loader.FailOnUnload(SceneC);

            Assert.Throws<SceneLoadException>(() =>
                Run(navigator.ClearHistoryAsync(SceneLayer.Overlay))
            );
            Assert.NotNull(loader.FindLoaded(SceneC));

            loader.ClearUnloadFailure(SceneC);
            Run(navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.IsNull(loader.FindLoaded(SceneC));
        }

        [Test]
        public void Push_WhenPreviousUnloadFails_PreviousKeepsHandleAndRetrySucceeds()
        {
            Run(navigator.ResetToAsync(SceneA));
            loader.FailOnUnload(SceneA);

            Assert.Throws<SceneLoadException>(() => Run(navigator.PushAsync(SceneB)));
            Assert.AreSame(SceneA, navigator.Current);
            Assert.NotNull(loader.FindLoaded(SceneA));

            loader.ClearUnloadFailure(SceneA);
            Run(navigator.PushAsync(SceneB));

            Assert.AreSame(SceneB, navigator.Current);
            Assert.IsNull(
                loader.FindLoaded(SceneA),
                "The retry unloads the previous scene whose handle was kept."
            );
        }

        // M1: 入場コールバックが例外を投げても、遷移自体は確定済みという契約を固定する。
        [Test]
        public void Push_WhenEnterThrows_TransitionIsCommitted()
        {
            Run(navigator.ResetToAsync(SceneA));
            entryB.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(SceneB)));

            Assert.AreSame(SceneB, navigator.Current);
            Assert.AreEqual(2, navigator.Depth);
            Assert.IsFalse(navigator.IsTransitioning);

            Run(navigator.PopAsync());
            Assert.AreSame(SceneA, navigator.Current);
        }

        [Test]
        public void Pop_WhenTargetEnterThrows_TransitionIsCommitted()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));
            entryA.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PopAsync()));

            Assert.AreSame(SceneA, navigator.Current);
            Assert.AreEqual(1, navigator.Depth);
            Assert.IsFalse(navigator.IsTransitioning);
        }
    }
}
