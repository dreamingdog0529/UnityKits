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
