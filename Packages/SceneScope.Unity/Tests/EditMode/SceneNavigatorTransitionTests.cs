using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using VContainer.Unity;

namespace UnityKits.SceneScope.Tests.EditMode
{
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
            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, _navigator.TransitionProgressState.Value);
            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, _navigator.TransitionProgressState.Value);
        }

        [Test]
        public void TransitionState_DuringDeferredPush_ReportsProgress()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.DeferLoad(_sceneB);

            var push = _navigator.PushAsync(_sceneB);

            Assert.IsTrue(_navigator.IsTransitioningState.Value);
            Assert.IsTrue(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0.5f, _navigator.TransitionProgressState.Value, "The fake reports 0.5 mid-load, and the navigator republishes it.");

            _loader.CompleteDeferredLoad(_sceneB);
            Run(push);

            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(1f, _navigator.TransitionProgressState.Value, "Progress is held at 1 after a successful transition.");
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

            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, _navigator.TransitionProgressState.Value);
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
        public void ClearHistoryAsync_KeepsTopAndDropsHistory()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.ClearHistoryAsync());

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.IsFalse(_navigator.Depth > 1);
            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(0, _entryB.ExitContexts.Count, "The surviving top entry is not exited.");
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
            Assert.IsFalse(_navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, _navigator.TransitionProgressState.Value);

            _loader.CompleteDeferredLoad(_sceneB);

            Assert.IsNull(_loader.FindLoaded(_sceneB), "The orphaned load must be unloaded by the navigator's cleanup.");
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);

            Run(_navigator.PushAsync(_sceneC));
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void LoaderThatThrowsOperationCanceled_BreaksContract()
        {
            var navigator = new SceneNavigator(new OperationCanceledLoader());

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetToAsync(_sceneA)));

            Assert.AreEqual(0, navigator.Depth);
            Assert.IsNull(navigator.Current);
            Assert.IsFalse(navigator.IsTransitioningState.Value);
            Assert.AreEqual(0f, navigator.TransitionProgressState.Value);
        }

        [Test]
        public void LoaderCancellation_LeavesGateUsableForLaterOperations()
        {
            var navigator = new SceneNavigator(new FailOnceCanceledLoader(_loader));

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetToAsync(_sceneA)));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Run(navigator.ResetToAsync(_sceneA, timeout.Token));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(_sceneA, navigator.Current);
        }

        [Test]
        public void LoaderCancellation_WithUncancelledCallerToken_LeavesGateUsableForLaterOperations()
        {
            var navigator = new SceneNavigator(new FailOnceCanceledLoader(_loader));
            using var caller = new CancellationTokenSource();

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetToAsync(_sceneA, caller.Token)));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Run(navigator.ResetToAsync(_sceneA, timeout.Token));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(_sceneA, navigator.Current);
        }

        [Test]
        public void LoadRace_DecidesOwnerExactlyOnce()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.DeferLoad(_sceneB);
            using var cts = new CancellationTokenSource();

            var push = _navigator.PushAsync(_sceneB, cts.Token);
            _loader.CompleteDeferredLoad(_sceneB);
            cts.Cancel();
            Run(push);

            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(1, _loader.LoadCounts[_sceneB]);
            var handle = _loader.FindLoaded(_sceneB);
            Assert.NotNull(handle);
            Assert.IsFalse(handle.Unloaded);
            var loadedCount = 0;
            foreach (var loaded in _loader.Loaded)
            {
                if (loaded.Reference == _sceneB)
                    loadedCount++;
            }

            Assert.AreEqual(1, loadedCount);
        }

        sealed class OperationCanceledLoader : ISceneLoader
        {
            public UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress) => UniTask.FromException<ILoadedScene>(new OperationCanceledException("Loader cancelled the load (injected)."));
        }

        sealed class FailOnceCanceledLoader : ISceneLoader
        {
            readonly ISceneLoader _inner;
            bool _failed;

            public FailOnceCanceledLoader(ISceneLoader inner) => _inner = inner;

            public UniTask<ILoadedScene> LoadAsync(SceneReference scene, IInstaller paramInstaller, IProgress<float> progress)
            {
                if (!_failed)
                {
                    _failed = true;
                    return UniTask.FromException<ILoadedScene>(new OperationCanceledException("Loader cancelled the load (injected)."));
                }

                return _inner.LoadAsync(scene, paramInstaller, progress);
            }
        }
    }
}
