using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.Navigation.R3.Tests
{
    [TestFixture]
    public sealed class NavigationR3Tests
    {
        private static readonly int[] _expectedStackCounts = { 0, 1, 2 };
        private static readonly bool[] _expectedTransitioningToggle = { true, false };
        private static readonly int[] _expectedSingleStackCount = { 1 };
        private static readonly string?[] _expectedSingleSceneName = { "A" };
        private static readonly float[] _expectedFifoProgresses = { 0f, 0.25f, 0.5f, 1f };
        private static readonly string?[] _expectedFifoSceneNames = { null, "First", "Second", "Third" };
        private static readonly bool[] _expectedInitialFalse = { false };

        private sealed class FakeSceneSource : SceneSource
        {
            public FakeSceneSource(string name) => Name = name;

            public override string Name { get; }
        }

        private sealed class FakeSceneHandle : ISceneHandle
        {
            public FakeSceneHandle(string name) => Name = name;

            public string Name { get; }

            public bool IsUnloaded { get; private set; }

            public SceneHandler? Handler => null;

            public IScreenNavigator? ScreenNavigator => null;

            public IReadOnlyList<IAsyncDisposable> AsyncCleanups => Array.Empty<IAsyncDisposable>();

            public void Activate() { }

            public ValueTask UnloadAsync()
            {
                IsUnloaded = true;
                return default;
            }

            public ValueTask DisposeAsync() => UnloadAsync();
        }

        private sealed class FakeBackend : ISceneBackend
        {
            public ValueTask<ISceneHandle> LoadAsync(
                SceneSource source,
                SceneLoadRequest request,
                IProgress<float>? progress = null,
                CancellationToken cancellationToken = default
            )
            {
                progress?.Report(0.5f);
                return new ValueTask<ISceneHandle>(new FakeSceneHandle(source.Name));
            }
        }

        private sealed class TrackingSceneNavigator : ISceneNavigator
        {
            private readonly List<SceneSource> _stack = new();
            private Action<bool>? _isTransitioningChanged;
            private Action<float>? _transitionProgressChanged;
            private Action<IReadOnlyList<SceneSource>>? _stackChanged;
            private Action<SceneTransitionEvent>? _transitionCompleted;

            public int IsTransitioningSubscriberCount { get; private set; }

            public int TransitionProgressSubscriberCount { get; private set; }

            public int StackSubscriberCount { get; private set; }

            public int Count => _stack.Count;

            public bool CanGoBack => _stack.Count >= 2;

            public SceneSource? Current => _stack.Count > 0 ? _stack[^1] : null;

            public IReadOnlyList<SceneSource> Stack => _stack;

            public bool IsTransitioning { get; private set; }

            public float TransitionProgress { get; private set; }

            public event Action<bool>? IsTransitioningChanged
            {
                add
                {
                    _isTransitioningChanged += value;
                    IsTransitioningSubscriberCount++;
                }
                remove
                {
                    _isTransitioningChanged -= value;
                    IsTransitioningSubscriberCount--;
                }
            }

            public event Action<float>? TransitionProgressChanged
            {
                add
                {
                    _transitionProgressChanged += value;
                    TransitionProgressSubscriberCount++;
                }
                remove
                {
                    _transitionProgressChanged -= value;
                    TransitionProgressSubscriberCount--;
                }
            }

            public event Action<IReadOnlyList<SceneSource>>? StackChanged
            {
                add
                {
                    _stackChanged += value;
                    StackSubscriberCount++;
                }
                remove
                {
                    _stackChanged -= value;
                    StackSubscriberCount--;
                }
            }

            public event Action<SceneTransitionEvent>? TransitionCompleted
            {
                add => _transitionCompleted += value;
                remove => _transitionCompleted -= value;
            }

            public void EmitTransitioning(bool value)
            {
                IsTransitioning = value;
                _isTransitioningChanged?.Invoke(value);
            }

            public void EmitProgress(float value)
            {
                TransitionProgress = value;
                _transitionProgressChanged?.Invoke(value);
            }

            public void EmitPush(string name)
            {
                _stack.Add(new FakeSceneSource(name));
                _stackChanged?.Invoke(_stack.ToArray());
            }

            public ValueTask PushAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask PushAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask PushAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask ReplaceAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask ReplaceAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask ReplaceAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask ResetAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask ResetAsync<TArg>(
                SceneSource scene,
                TArg argument,
                CancellationToken cancellationToken = default
            )
                where TArg : notnull => default;

            public ValueTask ResetAsync(
                SceneSource scene,
                SceneLoadRequest request,
                CancellationToken cancellationToken = default
            ) => default;

            public ValueTask PopAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryPopAsync(CancellationToken cancellationToken = default) => new(false);

            public ValueTask PopToAsync(SceneSource scene, CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryPopToAsync(SceneSource scene, CancellationToken cancellationToken = default) =>
                new(false);

            public ValueTask TrimHistoryAsync(CancellationToken cancellationToken = default) => default;

            public ValueTask<bool> TryGoBackAsync(CancellationToken cancellationToken = default) => new(false);
        }

        private sealed class HomeRoute : ScreenRoute { }

        private sealed class DetailRoute : ScreenRoute { }

        private sealed class HomeScreen : Screen<HomeRoute> { }

        private sealed class DetailScreen : Screen<DetailRoute> { }

        [Test]
        public async Task SceneNavigator_ObserveExtensions_ReplayAndUnsubscribe()
        {
            using var nav = new SceneNavigator(new FakeBackend());
            var transitioning = new List<bool>();
            var progresses = new List<float>();
            var currents = new List<string?>();
            var completed = new List<SceneTransitionEvent>();

            using var d1 = nav.ObserveIsTransitioning(replayCurrent: true).Subscribe(v => transitioning.Add(v));
            using var d2 = nav.ObserveTransitionProgress(replayCurrent: true).Subscribe(v => progresses.Add(v));
            using var d3 = nav.ObserveCurrent(replayCurrent: true).Subscribe(s => currents.Add(s?.Name));
            using var d4 = nav.ObserveTransitionCompleted().Subscribe(e => completed.Add(e));

            Assert.That(transitioning, Has.Count.EqualTo(1));
            Assert.That(transitioning[0], Is.False);
            Assert.That(progresses, Has.Count.EqualTo(1));
            Assert.That(progresses[0], Is.EqualTo(0f));
            Assert.That(currents, Is.EqualTo(new string?[] { null }));

            await nav.PushAsync(new FakeSceneSource("Title"));
            await nav.PushAsync(new FakeSceneSource("Game"));

            Assert.That(currents, Is.EqualTo(new string?[] { null, "Title", "Game" }));
            Assert.That(completed.Count, Is.EqualTo(2));
            Assert.That(progresses, Does.Contain(0.5f));
            Assert.That(progresses[^1], Is.EqualTo(1f));

            d3.Dispose();
            await nav.PopAsync();
            Assert.That(currents.Count, Is.EqualTo(3));
        }

        [Test]
        public async Task ScreenNavigator_ObserveExtensions_ReplayAndUnsubscribe()
        {
            await using var nav = ScreenNavigator
                .Create()
                .Add<HomeRoute>(() => new HomeScreen())
                .Add<DetailRoute>(() => new DetailScreen())
                .Build();

            var stackCounts = new List<int>();
            var currentTypes = new List<string?>();
            var completed = new List<ScreenTransitionEvent>();

            using var d1 = nav.ObserveStack(replayCurrent: true).Subscribe(s => stackCounts.Add(s.Count));
            using var d2 = nav.ObserveCurrent(replayCurrent: false).Subscribe(r => currentTypes.Add(r?.GetType().Name));
            using var d3 = nav.ObserveTransitionCompleted().Subscribe(e => completed.Add(e));

            Assert.That(stackCounts, Has.Count.EqualTo(1));
            Assert.That(stackCounts[0], Is.EqualTo(0));
            Assert.That(currentTypes, Is.Empty);

            await nav.PushAsync(new HomeRoute());
            await nav.PushAsync(new DetailRoute());

            Assert.That(stackCounts, Is.EqualTo(_expectedStackCounts));
            Assert.That(currentTypes, Is.EqualTo(new string?[] { nameof(HomeRoute), nameof(DetailRoute) }));
            Assert.That(completed.Count, Is.EqualTo(2));
        }

        [Test]
        public void AllExtensions_ThrowOnNullNavigator()
        {
            ISceneNavigator nullScene = null!;
            IScreenNavigator nullScreen = null!;

            Assert.Throws<ArgumentNullException>(() => nullScene.ObserveIsTransitioning());
            Assert.Throws<ArgumentNullException>(() => nullScene.ObserveTransitionProgress());
            Assert.Throws<ArgumentNullException>(() => nullScene.ObserveStack());
            Assert.Throws<ArgumentNullException>(() => nullScene.ObserveCurrent());
            Assert.Throws<ArgumentNullException>(() => nullScene.ObserveTransitionCompleted());

            Assert.Throws<ArgumentNullException>(() => nullScreen.ObserveIsTransitioning());
            Assert.Throws<ArgumentNullException>(() => nullScreen.ObserveStack());
            Assert.Throws<ArgumentNullException>(() => nullScreen.ObserveCurrent());
            Assert.Throws<ArgumentNullException>(() => nullScreen.ObserveTransitionCompleted());
        }

        [Test]
        public async Task ObserveExtensions_ReplayCurrentFalse_DoesNotEmitInitialValue()
        {
            using var sceneNav = new SceneNavigator(new FakeBackend());
            await using var screenNav = ScreenNavigator.Create().Add<HomeRoute>(() => new HomeScreen()).Build();

            var sceneTransitioning = new List<bool>();
            var sceneProgress = new List<float>();
            var sceneStacks = new List<int>();
            var sceneCurrents = new List<string?>();
            var screenTransitioning = new List<bool>();
            var screenStacks = new List<int>();

            using var d1 = sceneNav
                .ObserveIsTransitioning(replayCurrent: false)
                .Subscribe(v => sceneTransitioning.Add(v));
            using var d2 = sceneNav
                .ObserveTransitionProgress(replayCurrent: false)
                .Subscribe(v => sceneProgress.Add(v));
            using var d3 = sceneNav.ObserveStack(replayCurrent: false).Subscribe(s => sceneStacks.Add(s.Count));
            using var d4 = sceneNav.ObserveCurrent(replayCurrent: false).Subscribe(s => sceneCurrents.Add(s?.Name));
            using var d5 = screenNav
                .ObserveIsTransitioning(replayCurrent: false)
                .Subscribe(v => screenTransitioning.Add(v));
            using var d6 = screenNav.ObserveStack(replayCurrent: false).Subscribe(s => screenStacks.Add(s.Count));

            Assert.That(sceneTransitioning, Is.Empty);
            Assert.That(sceneProgress, Is.Empty);
            Assert.That(sceneStacks, Is.Empty);
            Assert.That(sceneCurrents, Is.Empty);
            Assert.That(screenTransitioning, Is.Empty);
            Assert.That(screenStacks, Is.Empty);

            await sceneNav.PushAsync(new FakeSceneSource("A"));
            await screenNav.PushAsync(new HomeRoute());

            Assert.That(sceneTransitioning, Is.EqualTo(_expectedTransitioningToggle));
            Assert.That(sceneProgress, Does.Contain(0.5f));
            Assert.That(sceneStacks, Is.EqualTo(_expectedSingleStackCount));
            Assert.That(sceneCurrents, Is.EqualTo(_expectedSingleSceneName));
            Assert.That(screenTransitioning, Is.EqualTo(_expectedTransitioningToggle));
            Assert.That(screenStacks, Is.EqualTo(_expectedSingleStackCount));
        }

        [Test]
        public void ObserveExtensions_CapturesSynchronousChangeDuringInitialReplay()
        {
            using var nav = new SceneNavigator(new FakeBackend());
            var observed = new List<string?>();
            var triggered = false;

            using var sub = nav.ObserveCurrent(replayCurrent: true)
                .Subscribe(scene =>
                {
                    observed.Add(scene?.Name);
                    if (!triggered)
                    {
                        triggered = true;
                        nav.PushAsync(new FakeSceneSource("Triggered")).AsTask().GetAwaiter().GetResult();
                    }
                });

            Assert.That(observed, Is.EqualTo(new string?[] { null, "Triggered" }));
        }

        [Test]
        public void ObserveExtensions_CapturesMultipleSynchronousChangesInFifoOrderDuringInitialReplay()
        {
            var nav = new TrackingSceneNavigator();
            var progresses = new List<float>();
            var progressTriggered = false;

            using var progressSub = nav.ObserveTransitionProgress(replayCurrent: true)
                .Subscribe(value =>
                {
                    progresses.Add(value);
                    if (!progressTriggered)
                    {
                        progressTriggered = true;
                        nav.EmitProgress(0.25f);
                        nav.EmitProgress(0.5f);
                        nav.EmitProgress(1f);
                    }
                });

            Assert.That(progresses, Is.EqualTo(_expectedFifoProgresses));

            var currents = new List<string?>();
            var currentTriggered = false;

            using var currentSub = nav.ObserveCurrent(replayCurrent: true)
                .Subscribe(scene =>
                {
                    currents.Add(scene?.Name);
                    if (!currentTriggered)
                    {
                        currentTriggered = true;
                        nav.EmitPush("First");
                        nav.EmitPush("Second");
                        nav.EmitPush("Third");
                    }
                });

            Assert.That(currents, Is.EqualTo(_expectedFifoSceneNames));
        }

        [Test]
        public void ObserveExtensions_Take1_UnsubscribesWithoutManualDispose()
        {
            var nav = new TrackingSceneNavigator();
            var transitioning = new List<bool>();
            var currents = new List<string?>();

            _ = nav.ObserveIsTransitioning(replayCurrent: true).Take(1).Subscribe(v => transitioning.Add(v));
            _ = nav.ObserveCurrent(replayCurrent: true).Take(1).Subscribe(s => currents.Add(s?.Name));

            Assert.That(nav.IsTransitioningSubscriberCount, Is.EqualTo(0));
            Assert.That(nav.StackSubscriberCount, Is.EqualTo(0));

            nav.EmitTransitioning(true);
            nav.EmitPush("Title");

            Assert.That(transitioning, Is.EqualTo(_expectedInitialFalse));
            Assert.That(currents, Is.EqualTo(new string?[] { null }));
        }

        [Test]
        public void ObserveExtensions_InitialNotificationException_Unsubscribes()
        {
            var nav = new TrackingSceneNavigator();
            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => throw ex);
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    nav.ObserveIsTransitioning(replayCurrent: true)
                        .Subscribe(_ => throw new InvalidOperationException("initial notification failed"))
                );
                Assert.That(nav.IsTransitioningSubscriberCount, Is.EqualTo(0));

                Assert.Throws<InvalidOperationException>(() =>
                    nav.ObserveCurrent(replayCurrent: true)
                        .Subscribe(_ => throw new InvalidOperationException("initial notification failed"))
                );
                Assert.That(nav.StackSubscriberCount, Is.EqualTo(0));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [Test]
        public async Task ObserveExtensions_Take1_AndDoubleDispose_AreSafe()
        {
            using var nav = new SceneNavigator(new FakeBackend());
            var observed = new List<string?>();

            var sub = nav.ObserveCurrent(replayCurrent: true).Take(1).Subscribe(scene => observed.Add(scene?.Name));
            sub.Dispose();
            sub.Dispose();

            await nav.PushAsync(new FakeSceneSource("Title"));

            Assert.That(observed, Is.EqualTo(new string?[] { null }));
        }
    }
}
