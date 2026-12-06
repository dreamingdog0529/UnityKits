using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorTransitionTests
    {
        private static readonly SceneSource _sceneA = SceneSource.FromPath("FakeA");
        private static readonly SceneSource _sceneB = SceneSource.FromPath("FakeB");
        private static readonly SceneSource _sceneC = SceneSource.FromPath("FakeC");

        private FakeSceneLoader _loader = null!;
        private FakeSceneHandler _entryA = null!;
        private FakeSceneHandler _entryB = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneHandler();
            _entryB = new FakeSceneHandler();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB).Register(_sceneC);
            _navigator = new SceneNavigator(_loader);
        }

        [TearDown]
        public void TearDown() => _navigator.Dispose();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void TransitionState_IdleByDefault()
        {
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(0f, _navigator.TransitionProgress.CurrentValue);
        }

        [Test]
        public void TransitionState_DuringDeferredPush_ReportsProgress()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _loader.DeferLoad(_sceneB);

            var push = _navigator.PushAsync(_sceneB);

            Assert.IsTrue(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(0.5f, _navigator.TransitionProgress.CurrentValue);

            _loader.CompleteDeferredLoad(_sceneB);
            Run(push);

            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(1f, _navigator.TransitionProgress.CurrentValue);
            Assert.AreSame(_sceneB, _navigator.Current);
        }

        [Test]
        public void TransitionState_ReactivePropertyPublishesCurrentThenChanges()
        {
            var observed = new List<bool>();
            using var subscription = _navigator.IsTransitioning.Subscribe(value => observed.Add(value));

            Assert.AreEqual(new[] { false }, observed);

            _loader.DeferLoad(_sceneA);
            var reset = _navigator.ResetAsync(_sceneA);
            Assert.AreEqual(new[] { false, true }, observed);

            _loader.CompleteDeferredLoad(_sceneA);
            Run(reset);
            Assert.AreEqual(new[] { false, true, false }, observed);
        }

        [Test]
        public void TransitionState_WhenLoadFails_ResetsProgressAndEndsTransition()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _loader.FailOnLoad(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(0f, _navigator.TransitionProgress.CurrentValue);
        }

        [Test]
        public void TryPop_WithSingleEntry_ReturnsFalseWithoutThrowing()
        {
            Run(_navigator.ResetAsync(_sceneA));

            var popped = Run(_navigator.TryPopAsync());

            Assert.IsFalse(popped);
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryPop_WithPreviousScene_ReturnsTrueAndGoesBack()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            var popped = Run(_navigator.TryPopAsync());

            Assert.IsTrue(popped);
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreSame(_sceneA, _navigator.Current);
        }

        [Test]
        public void TrimHistoryAsync_KeepsTopAndDropsHistory()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.TrimHistoryAsync());

            Assert.AreEqual(1, _navigator.Count);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(new[] { _sceneB }, _navigator.Stack);
            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(0, _entryB.ExitContexts.Count);
        }

        [Test]
        public void Push_WhenCanceledDuringLoad_OrphanedLoadIsUnloadedAndGateReleased()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _loader.DeferLoad(_sceneB);
            using var cts = new CancellationTokenSource();

            var push = _navigator.PushAsync(_sceneB, cts.Token);
            cts.Cancel();

            Assert.Throws<OperationCanceledException>(() => Run(push));
            Assert.IsFalse(_navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(0f, _navigator.TransitionProgress.CurrentValue);

            _loader.CompleteDeferredLoad(_sceneB);

            Assert.IsNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreSame(_sceneA, _navigator.Current);

            Run(_navigator.PushAsync(_sceneC));
            Assert.AreEqual(2, _navigator.Count);
        }

        [Test]
        public void LoaderThatThrowsOperationCanceled_LeavesNavigatorIdle()
        {
            using var navigator = new SceneNavigator(new OperationCanceledLoader());

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetAsync(_sceneA)));

            Assert.AreEqual(0, navigator.Count);
            Assert.IsNull(navigator.Current);
            Assert.IsFalse(navigator.IsTransitioning.CurrentValue);
            Assert.AreEqual(0f, navigator.TransitionProgress.CurrentValue);
        }

        [Test]
        public void LoaderCancellation_LeavesGateUsableForLaterOperations()
        {
            using var navigator = new SceneNavigator(new FailOnceCanceledLoader(_loader));

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetAsync(_sceneA)));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Run(navigator.ResetAsync(_sceneA, timeout.Token));

            Assert.AreEqual(1, navigator.Count);
            Assert.AreSame(_sceneA, navigator.Current);
        }

        [Test]
        public void LoaderCancellation_WithUncanceledCallerToken_LeavesGateUsableForLaterOperations()
        {
            using var navigator = new SceneNavigator(new FailOnceCanceledLoader(_loader));
            using var caller = new CancellationTokenSource();

            Assert.Throws<OperationCanceledException>(() => Run(navigator.ResetAsync(_sceneA, caller.Token)));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Run(navigator.ResetAsync(_sceneA, timeout.Token));

            Assert.AreEqual(1, navigator.Count);
            Assert.AreSame(_sceneA, navigator.Current);
        }

        [Test]
        public void LoadRace_DecidesOwnerExactlyOnce()
        {
            Run(_navigator.ResetAsync(_sceneA));
            _loader.DeferLoad(_sceneB);
            using var cts = new CancellationTokenSource();

            var push = _navigator.PushAsync(_sceneB, cts.Token);
            _loader.CompleteDeferredLoad(_sceneB);
            cts.Cancel();
            Run(push);

            Assert.AreEqual(2, _navigator.Count);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(1, _loader.LoadCounts[_sceneB]);
            var handle = _loader.FindLoaded(_sceneB);
            Assert.NotNull(handle);
            Assert.IsFalse(handle!.Unloaded);
            var loadedCount = 0;
            foreach (var loaded in _loader.Loaded)
            {
                if (Equals(loaded.Reference, _sceneB))
                    loadedCount++;
            }

            Assert.AreEqual(1, loadedCount);
        }

        [Test]
        public void Logger_ReceivesTransitionRecord()
        {
            var logger = new ListLogger<SceneNavigator>();
            using var navigator = new SceneNavigator(_loader, logger);

            Run(navigator.ResetAsync(_sceneA));

            Assert.IsTrue(logger.Messages.Exists(message => message.Contains("Reset")));
        }

        private sealed class OperationCanceledLoader : ILoadedSceneLoader
        {
            public UniTask<ILoadedScene> LoadAsync(SceneSource scene, IInstaller paramInstaller, IProgress<float> progress) => UniTask.FromException<ILoadedScene>(new OperationCanceledException("Loader canceled the load (injected)."));
        }

        private sealed class FailOnceCanceledLoader : ILoadedSceneLoader
        {
            private readonly ILoadedSceneLoader _inner;
            private bool _failed;

            public FailOnceCanceledLoader(ILoadedSceneLoader inner) => _inner = inner;

            public UniTask<ILoadedScene> LoadAsync(SceneSource scene, IInstaller paramInstaller, IProgress<float> progress)
            {
                if (!_failed)
                {
                    _failed = true;
                    return UniTask.FromException<ILoadedScene>(new OperationCanceledException("Loader canceled the load (injected)."));
                }

                return _inner.LoadAsync(scene, paramInstaller, progress);
            }
        }

        private sealed class ListLogger<T> : ILogger<T>
        {
            public List<string> Messages { get; } = new();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
