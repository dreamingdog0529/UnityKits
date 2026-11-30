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

        // I1: ライフサイクルコールバックの中からの遷移は、デッドロックではなく明示的な例外にする。
        [Test]
        public void Push_FromWithinEnterCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Exception inner = null;
            _entryB.EnterHook = async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await _navigator.PushAsync(_sceneC, timeout.Token);
                }
                catch (Exception ex)
                {
                    inner = ex;
                }
            };

            Run(_navigator.PushAsync(_sceneB));

            Assert.IsInstanceOf<InvalidOperationException>(
                inner,
                "A transition requested from inside a lifecycle callback must fail explicitly, not wait on the gate forever."
            );
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void Pop_FromWithinExitCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Exception inner = null;
            _entryA.ExitHook = async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try
                {
                    await _navigator.PopAsync(timeout.Token);
                }
                catch (Exception ex)
                {
                    inner = ex;
                }
            };

            Run(_navigator.PushAsync(_sceneB));

            Assert.IsInstanceOf<InvalidOperationException>(inner);
            Assert.AreSame(_sceneB, _navigator.Current);
        }

        // I2: 戻る入力が並行しても、フォールバックで戻るのは1回だけ。
        [Test]
        public void HandleBackInput_ConcurrentCalls_PopOnlyOnce()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));

            var source = new UniTaskCompletionSource<BackInputResult>();
            _entryC.BackInputHook = () => source.Task;

            var first = _navigator.HandleBackInputAsync();
            var second = _navigator.HandleBackInputAsync();
            source.TrySetResult(BackInputResult.GoBack);

            Assert.IsTrue(Run(first));
            Assert.IsTrue(
                Run(second),
                "The second call's target was already popped by the first call, so the press counts as handled."
            );
            Assert.AreEqual(
                1,
                _navigator.Layer(SceneLayer.Overlay).Depth,
                "Two concurrent back inputs must not pop two entries."
            );
            Assert.AreSame(_sceneB, _navigator.Layer(SceneLayer.Overlay).Current);
            Assert.AreEqual(1, _entryC.ExitContexts.Count);
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
        }

        // I4: Pop の戻り先のエントリポイント解決が例外を投げても、ゲートと遷移状態は解放される。
        [Test]
        public void Pop_WhenTargetEntrypointResolutionThrows_GateIsReleasedAndHandleKept()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.ThrowEntrypointOnNextLoad(_sceneA);

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.IsFalse(_navigator.IsTransitioning);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);

            Assert.IsTrue(
                Run(_navigator.TryPopAsync()),
                "The gate must be free and the loaded target handle must be kept for a retry."
            );
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        // I5: アンロード失敗時にハンドルを失わず、あとで再試行できる。
        [Test]
        public void Pop_WhenOutgoingUnloadFails_SceneStaysTrackedAndLaterCleanupRetries()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.FailOnUnload(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PopAsync()));

            Assert.NotNull(
                _loader.FindLoaded(_sceneB),
                "A scene whose unload failed must stay tracked."
            );
            Assert.AreSame(_sceneA, _navigator.Current);

            _loader.ClearUnloadFailure(_sceneB);
            Run(_navigator.ResetToAsync(_sceneC));

            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "A later ResetTo retries the unload of the tracked scene."
            );
        }

        [Test]
        public void ClearHistory_WhenPreservedUnloadFails_EntryStaysTrackedAndRetrySucceeds()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneC));
            Run(_navigator.PopAsync(SceneLayer.Overlay));
            _loader.FailOnUnload(_sceneC);

            Assert.Throws<SceneLoadException>(() =>
                Run(_navigator.ClearHistoryAsync(SceneLayer.Overlay))
            );
            Assert.NotNull(_loader.FindLoaded(_sceneC));

            _loader.ClearUnloadFailure(_sceneC);
            Run(_navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.IsNull(_loader.FindLoaded(_sceneC));
        }

        [Test]
        public void Push_WhenPreviousUnloadFails_PreviousKeepsHandleAndRetrySucceeds()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.FailOnUnload(_sceneA);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PushAsync(_sceneB)));
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.NotNull(_loader.FindLoaded(_sceneA));

            _loader.ClearUnloadFailure(_sceneA);
            Run(_navigator.PushAsync(_sceneB));

            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.IsNull(
                _loader.FindLoaded(_sceneA),
                "The retry unloads the previous scene whose handle was kept."
            );
        }

        // M1: 入場コールバックが例外を投げても、遷移自体は確定済みという契約を固定する。
        [Test]
        public void Push_WhenEnterThrows_TransitionIsCommitted()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryB.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.IsFalse(_navigator.IsTransitioning);

            Run(_navigator.PopAsync());
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void Pop_WhenTargetEnterThrows_TransitionIsCommitted()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _entryA.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.IsFalse(_navigator.IsTransitioning);
        }
    }
}
