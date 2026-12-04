using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorReviewRegressionTests
    {
        private static readonly SceneReference _sceneA = SceneReference.FromPath("FakeA");
        private static readonly SceneReference _sceneB = SceneReference.FromPath("FakeB");
        private static readonly SceneReference _sceneC = SceneReference.FromPath("FakeC");

        private FakeSceneLoader _loader = null!;
        private FakeSceneEntrypoint _entryA = null!;
        private FakeSceneEntrypoint _entryB = null!;
        private FakeSceneEntrypoint _entryC = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _entryC = new FakeSceneEntrypoint();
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
            Run(_navigator.ResetToAsync(_sceneA));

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
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void Pop_FromWithinExitCallback_ThrowsInvalidOperationInsteadOfDeadlocking()
        {
            Run(_navigator.ResetToAsync(_sceneA));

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
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PushAsync(_sceneC));

            var source = new UniTaskCompletionSource<BackInputResult>();
            _entryC.BackInputHook = () => source.Task;

            var first = _navigator.HandleBackInputAsync();
            var second = _navigator.HandleBackInputAsync();
            source.TrySetResult(BackInputResult.GoBack);

            Assert.IsTrue(Run(first));
            Assert.IsTrue(Run(second));
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(1, _entryC.ExitContexts.Count);
            Assert.AreEqual(1, _entryB.ExitContexts.Count);
        }

        [Test]
        public void Pop_WhenTargetEntrypointResolutionThrows_GateIsReleasedAndHandleKept()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.ThrowEntrypointOnNextLoad(_sceneA);

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void Pop_WhenOutgoingUnloadFails_SceneStaysTrackedAndLaterCleanupRetries()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _loader.FailOnUnload(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PopAsync()));

            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.AreSame(_sceneA, _navigator.Current);

            _loader.ClearUnloadFailure(_sceneB);
            Run(_navigator.ResetToAsync(_sceneC));

            Assert.IsNull(_loader.FindLoaded(_sceneB));
        }

        [Test]
        public void ClearHistory_WhenPreservedUnloadFails_EntryStaysTrackedAndRetrySucceeds()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PushAsync(_sceneC));
            _loader.FailOnUnload(_sceneC);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PopAsync()));
            Assert.NotNull(_loader.FindLoaded(_sceneC));

            Assert.Throws<SceneLoadException>(() => Run(_navigator.ClearHistoryAsync()));
            Assert.NotNull(_loader.FindLoaded(_sceneC));

            _loader.ClearUnloadFailure(_sceneC);
            Run(_navigator.ClearHistoryAsync());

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
            Assert.IsNull(_loader.FindLoaded(_sceneA));
        }

        [Test]
        public void Push_WhenEnterThrows_TransitionIsCommitted()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryB.EnterException = new InvalidOperationException("enter failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(2, _navigator.Depth);
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);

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
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
        }
    }
}
