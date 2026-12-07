using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests
{
    [TestFixture]
    public sealed class SceneNavigatorTests
    {
        private sealed class FakeSceneSource : SceneSource, IEquatable<FakeSceneSource>
        {
            public FakeSceneSource(string name) => Name = name;

            public override string Name { get; }

            public bool Equals(FakeSceneSource? other) =>
                other is not null && string.Equals(Name, other.Name, StringComparison.Ordinal);

            public override bool Equals(object? obj) => obj is FakeSceneSource other && Equals(other);

            public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Name);

            public override string ToString() => Name;
        }

        private sealed class RecordingSceneHandle : ISceneHandle
        {
            private readonly Func<ValueTask>? _onUnload;

            public RecordingSceneHandle(
                string name,
                SceneHandler? handler = null,
                IScreenNavigator? screenNavigator = null,
                IReadOnlyList<IAsyncDisposable>? cleanups = null,
                Func<ValueTask>? onUnload = null
            )
            {
                Name = name;
                Handler = handler;
                ScreenNavigator = screenNavigator;
                AsyncCleanups = cleanups ?? Array.Empty<IAsyncDisposable>();
                _onUnload = onUnload;
            }

            public string Name { get; }

            public bool IsUnloaded { get; private set; }

            public int ActivateCount { get; private set; }

            public int UnloadCount { get; private set; }

            public SceneHandler? Handler { get; }

            public IScreenNavigator? ScreenNavigator { get; }

            public IReadOnlyList<IAsyncDisposable> AsyncCleanups { get; }

            public void Activate() => ActivateCount++;

            public async ValueTask UnloadAsync()
            {
                UnloadCount++;
                if (_onUnload is not null)
                {
                    await _onUnload();
                }

                IsUnloaded = true;
            }

            public ValueTask DisposeAsync() => UnloadAsync();
        }

        private sealed class FakeSceneBackend : ISceneBackend
        {
            private readonly Func<SceneSource, SceneLoadRequest, IProgress<float>?, ValueTask<ISceneHandle>> _load;

            public FakeSceneBackend(
                Func<SceneSource, SceneLoadRequest, IProgress<float>?, ValueTask<ISceneHandle>> load
            )
            {
                _load = load;
            }

            public List<(SceneSource Source, SceneLoadRequest Request)> Requests { get; } = new();

            public ValueTask<ISceneHandle> LoadAsync(
                SceneSource source,
                SceneLoadRequest request,
                IProgress<float>? progress = null,
                CancellationToken cancellationToken = default
            )
            {
                Requests.Add((source, request));
                return _load(source, request, progress);
            }
        }

        private sealed class StatefulSceneHandler : SceneHandler<string>
        {
            private readonly List<string> _log;
            private readonly string _tag;
            private readonly Func<BackHandling>? _onBack;
            private readonly Func<ValueTask>? _onEnterExtra;

            public StatefulSceneHandler(
                List<string> log,
                string tag,
                Func<BackHandling>? onBack = null,
                Func<ValueTask>? onEnterExtra = null
            )
            {
                _log = log;
                _tag = tag;
                _onBack = onBack;
                _onEnterExtra = onEnterExtra;
            }

            public string? RestoredState { get; private set; }

            public string? ReceivedArgument { get; private set; }

            public string? StateToCapture { get; set; }

            protected override async ValueTask OnEnterAsync(
                SceneEnterContext context,
                string? restoredState,
                CancellationToken cancellationToken
            )
            {
                RestoredState = restoredState;
                if (context.TryGetArgument<string>(out var arg))
                {
                    ReceivedArgument = arg;
                }

                _log.Add($"enter:{_tag}:{context.Mode}");
                if (_onEnterExtra is not null)
                {
                    await _onEnterExtra();
                }
            }

            public override ValueTask OnExitAsync(SceneExitContext context, CancellationToken cancellationToken)
            {
                _log.Add($"exit:{_tag}:{context.Mode}");
                return default;
            }

            public override ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken)
            {
                var handling = _onBack is not null ? _onBack() : BackHandling.Propagate;
                _log.Add($"back:{_tag}:{handling}");
                return new ValueTask<BackHandling>(handling);
            }

            protected override string? CaptureState()
            {
                _log.Add($"capture:{_tag}");
                return StateToCapture;
            }
        }

        private sealed class RecordingAsyncCleanup : IAsyncDisposable
        {
            private readonly List<string> _log;
            private readonly string _name;

            public RecordingAsyncCleanup(List<string> log, string name)
            {
                _log = log;
                _name = name;
            }

            public ValueTask DisposeAsync()
            {
                _log.Add($"cleanup:{_name}");
                return default;
            }
        }

        private sealed class DummyRoute : ScreenRoute { }

        private sealed class DummyScreen : Screen<DummyRoute>
        {
            private readonly Func<BackHandling> _onBack;

            public DummyScreen(Func<BackHandling> onBack) => _onBack = onBack;

            public override ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) => new(_onBack());
        }

        [Test]
        public async Task PushPopReplaceReset_ManagesStackStateAndEvents()
        {
            var log = new List<string>();
            var handlers = new Dictionary<string, StatefulSceneHandler>();
            var backend = new FakeSceneBackend(
                (source, _, progress) =>
                {
                    progress?.Report(0.5f);
                    var handler = new StatefulSceneHandler(log, source.Name)
                    {
                        StateToCapture = $"state-{source.Name}",
                    };
                    handlers[source.Name] = handler;
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name, handler));
                }
            );

            using var nav = SceneNavigator
                .Create(backend)
                .WithDefaultPhysicsMode(ScenePhysicsMode.Physics3D)
                .WithDefaultPriority(42)
                .Build();

            var transitioningEvents = new List<bool>();
            var progressEvents = new List<float>();
            var completedEvents = new List<SceneTransitionEvent>();
            var stackEvents = new List<int>();
            nav.IsTransitioningChanged += v => transitioningEvents.Add(v);
            nav.TransitionProgressChanged += p => progressEvents.Add(p);
            nav.TransitionCompleted += e => completedEvents.Add(e);
            nav.StackChanged += s => stackEvents.Add(s.Count);

            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");
            var c = new FakeSceneSource("C");

            await nav.To(a).WithArgument("hello").PushAsync();
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.CanGoBack, Is.False);
            Assert.That(nav.Current, Is.EqualTo(a));
            Assert.That(handlers["A"].ReceivedArgument, Is.EqualTo("hello"));
            Assert.That(backend.Requests[0].Request.Options.PhysicsMode, Is.EqualTo(ScenePhysicsMode.Physics3D));
            Assert.That(backend.Requests[0].Request.Options.Priority, Is.EqualTo(42));

            await nav.PushAsync(b);
            Assert.That(nav.Count, Is.EqualTo(2));
            Assert.That(nav.CanGoBack, Is.True);

            await nav.PopAsync();
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(a));
            Assert.That(handlers["A"].RestoredState, Is.EqualTo("state-A"));
            Assert.That(handlers["A"].ReceivedArgument, Is.EqualTo("hello"));

            await nav.ReplaceAsync(c);
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(c));

            await nav.PushAsync(b);
            await nav.ResetAsync(a);
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(a));

            Assert.That(transitioningEvents, Does.Contain(true));
            Assert.That(transitioningEvents[^1], Is.False);
            Assert.That(progressEvents, Does.Contain(0.5f));
            Assert.That(progressEvents[^1], Is.EqualTo(1f));
            Assert.That(completedEvents.Count, Is.EqualTo(6));
            Assert.That(stackEvents[^1], Is.EqualTo(1));
        }

        [Test]
        public async Task TryGoBackAsync_ScreenConsumesFirst_ThenSceneHandler_ThenScenePop()
        {
            var log = new List<string>();
            var screenConsumes = true;
            var sceneConsumes = true;

            await using var screenNav = ScreenNavigator
                .Create()
                .Add<DummyRoute>(() =>
                    new DummyScreen(() => screenConsumes ? BackHandling.Handled : BackHandling.Propagate)
                )
                .Build();
            await screenNav.PushAsync(new DummyRoute());

            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var handler = new StatefulSceneHandler(log, source.Name, onBack: () =>
                        sceneConsumes ? BackHandling.Handled : BackHandling.Propagate
                    );
                    return new ValueTask<ISceneHandle>(
                        new RecordingSceneHandle(source.Name, handler, source.Name == "B" ? screenNav : null)
                    );
                }
            );

            using var sceneNav = new SceneNavigator(backend);
            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");

            await sceneNav.PushAsync(a);
            await sceneNav.PushAsync(b);

            // 1. Screen consumes back -> scene does not handle or pop
            Assert.That(await sceneNav.TryGoBackAsync(), Is.True);
            Assert.That(sceneNav.Current, Is.EqualTo(b));
            Assert.That(log, Does.Not.Contain("back:B:Handled"));

            // 2. Screen propagates (root screen returns false) -> SceneHandler consumes back
            screenConsumes = false;
            Assert.That(await sceneNav.TryGoBackAsync(), Is.True);
            Assert.That(sceneNav.Current, Is.EqualTo(b));
            Assert.That(log, Does.Contain("back:B:Handled"));

            // 3. Both Screen and SceneHandler propagate -> Scene pops back to A
            sceneConsumes = false;
            Assert.That(await sceneNav.TryGoBackAsync(), Is.True);
            Assert.That(sceneNav.Current, Is.EqualTo(a));
        }

        [Test]
        public async Task PopToAsync_AndTrimHistoryAsync_WorkAsExpected()
        {
            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var nav = new SceneNavigator(backend);
            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");
            var c = new FakeSceneSource("C");

            await nav.PushAsync(a);
            await nav.PushAsync(b);
            await nav.PushAsync(c);

            Assert.That(await nav.TryPopToAsync(new FakeSceneSource("Missing")), Is.False);
            await nav.PopToAsync(a);
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(a));

            await nav.PushAsync(b);
            await nav.PushAsync(c);
            await nav.TrimHistoryAsync();
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(c));
        }

        [Test]
        public async Task Exit_DisposesAsyncCleanupsInLifoOrder()
        {
            var log = new List<string>();
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var cleanups =
                        source.Name == "A"
                            ? new IAsyncDisposable[]
                            {
                                new RecordingAsyncCleanup(log, "first"),
                                new RecordingAsyncCleanup(log, "second"),
                            }
                            : Array.Empty<IAsyncDisposable>();
                    return new ValueTask<ISceneHandle>(
                        new RecordingSceneHandle(
                            source.Name,
                            new StatefulSceneHandler(log, source.Name),
                            cleanups: cleanups
                        )
                    );
                }
            );

            using var nav = new SceneNavigator(backend);
            await nav.PushAsync(new FakeSceneSource("A"));
            await nav.PushAsync(new FakeSceneSource("B"));

            var firstIdx = log.IndexOf("cleanup:first");
            var secondIdx = log.IndexOf("cleanup:second");
            Assert.That(secondIdx, Is.GreaterThanOrEqualTo(0));
            Assert.That(firstIdx, Is.GreaterThan(secondIdx));
        }

        [Test]
        public async Task CancellationDuringLoad_UnloadsLateHandleAndReleasesGate()
        {
            var pendingLoad = new TaskCompletionSource<ISceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var loadCount = 0;
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    loadCount++;
                    if (loadCount == 1)
                    {
                        return new ValueTask<ISceneHandle>(pendingLoad.Task);
                    }

                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name));
                }
            );

            using var nav = new SceneNavigator(backend);
            using var cts = new CancellationTokenSource();

            var pushTask = nav.PushAsync(new FakeSceneSource("Slow"), cts.Token).AsTask();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await pushTask);

            var lateHandle = new RecordingSceneHandle("Slow");
            pendingLoad.TrySetResult(lateHandle);

            // Next transition must succeed once background cleanup releases the gate
            await nav.PushAsync(new FakeSceneSource("Fast"));
            Assert.That(lateHandle.IsUnloaded, Is.True);
            Assert.That(nav.Current?.Name, Is.EqualTo("Fast"));
        }

        [Test]
        public async Task ReentrantTransitionInsideOnEnter_ThrowsInvalidOperationException()
        {
            SceneNavigator? nav = null;
            var log = new List<string>();
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var handler = new StatefulSceneHandler(log, source.Name, onEnterExtra: async () =>
                        await nav!.PushAsync(new FakeSceneSource("Nested"))
                    );
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name, handler));
                }
            );

            nav = new SceneNavigator(backend);
            using (nav)
            {
                Assert.ThrowsAsync<InvalidOperationException>(async () =>
                    await nav.PushAsync(new FakeSceneSource("A"))
                );
            }
        }

        [Test]
        public async Task NavigationBackCoordinator_ConsumesScreenFirstThenScene()
        {
            var screenHandled = true;
            await using var screenNav = ScreenNavigator
                .Create()
                .Add<DummyRoute>(() =>
                    new DummyScreen(() => screenHandled ? BackHandling.Handled : BackHandling.Propagate)
                )
                .Build();
            await screenNav.PushAsync(new DummyRoute());

            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var sceneNav = new SceneNavigator(backend);
            await sceneNav.PushAsync(new FakeSceneSource("A"));
            await sceneNav.PushAsync(new FakeSceneSource("B"));

            Assert.That(await NavigationBackCoordinator.TryGoBackAsync(screenNav, sceneNav), Is.True);
            Assert.That(sceneNav.Current?.Name, Is.EqualTo("B"));

            screenHandled = false;
            Assert.That(await NavigationBackCoordinator.TryGoBackAsync(screenNav, sceneNav), Is.True);
            Assert.That(sceneNav.Current?.Name, Is.EqualTo("A"));
        }
    }
}
