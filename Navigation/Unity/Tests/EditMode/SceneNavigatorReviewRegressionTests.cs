using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorReviewRegressionTests
    {
        private static readonly SceneSource _sceneA = SceneSource.FromPath("FakeA");
        private static readonly SceneSource _sceneB = SceneSource.FromPath("FakeB");
        private static readonly SceneSource _sceneC = SceneSource.FromPath("FakeC");

        private FakeSceneLoader _loader = null!;
        private FakeSceneHandler _entryA = null!;
        private FakeSceneHandler _entryB = null!;
        private FakeSceneHandler _entryC = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneHandler();
            _entryB = new FakeSceneHandler();
            _entryC = new FakeSceneHandler();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB).Register(_sceneC, _entryC);
            _navigator = new SceneNavigator(_loader);
        }

        [TearDown]
        public void TearDown() => _navigator.Dispose();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void Push_FromWithinEnterCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(_navigator.ResetAsync(_sceneA));

            Exception? inner = null;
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

            Assert.IsInstanceOf<InvalidOperationException>(inner);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(2, _navigator.Count);
        }

        [Test]
        public void Pop_FromWithinExitCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(_navigator.ResetAsync(_sceneA));

            Exception? inner = null;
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

        [Test]
        public void HandleBackInput_ConcurrentCalls_PopOnlyOnce()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PushAsync(_sceneC));

            var source = new UniTaskCompletionSource<BackHandling>();
            _entryC.BackInputHook = () => source.Task;

            var first = _navigator.TryGoBackAsync();
            var second = _navigator.TryGoBackAsync();
            source.TrySetResult(BackHandling.Propagate);

            Assert.IsTrue(Run(first));
            Assert.IsTrue(Run(second));
            Assert.AreEqual(2, _navigator.Count);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(1, _entryC.ExitContexts.Count);
            Assert.AreEqual(1, _entryB.ExitContexts.Count);
        }

        [Test]
        public void Pop_WhenTargetEntrypointResolutionThrows_GateIsReleasedAndHandleKept()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.ThrowEntrypointOnNextLoad(_sceneA);

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(2, _navigator.Count);
            Assert.AreSame(_sceneB, _navigator.Current);

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void Pop_WhenOutgoingUnloadFails_SceneStaysTrackedAndLaterCleanupRetries()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.FailOnUnload(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PopAsync()));

            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.AreSame(_sceneA, _navigator.Current);

            _loader.ClearUnloadFailure(_sceneB);
            Run(_navigator.ResetAsync(_sceneC));

            Assert.IsNull(_loader.FindLoaded(_sceneB));
        }

        [Test]
        public void ClearHistory_WhenPreservedUnloadFails_EntryStaysTrackedAndRetrySucceeds()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PushAsync(_sceneC));
            _loader.FailOnUnload(_sceneC);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PopAsync()));
            Assert.NotNull(_loader.FindLoaded(_sceneC));

            Assert.Throws<SceneLoadException>(() => Run(_navigator.TrimHistoryAsync()));
            Assert.NotNull(_loader.FindLoaded(_sceneC));

            _loader.ClearUnloadFailure(_sceneC);
            Run(_navigator.TrimHistoryAsync());

            Assert.IsNull(_loader.FindLoaded(_sceneC));
        }

        [Test]
        public void Push_WhenPreviousUnloadFails_PreviousKeepsHandleAndRetrySucceeds()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _loader.FailOnUnload(_sceneA);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PushAsync(_sceneB)));
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.NotNull(_loader.FindLoaded(_sceneA));

            _loader.ClearUnloadFailure(_sceneA);
            Run(_navigator.PushAsync(_sceneB));

            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.IsNull(_loader.FindLoaded(_sceneA));
        }

        [Test]
        public void Push_WhenEnterThrows_TransitionIsCommitted()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _entryB.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(2, _navigator.Count);
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);

            Run(_navigator.PopAsync());
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void Pop_WhenTargetEnterThrows_TransitionIsCommitted()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _entryA.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.AreEqual(1, _navigator.Count);
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
        }
    }
}
