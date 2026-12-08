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
        private static readonly float[] _expectedProgressValues = { 0.4f, 1f };
        private static readonly int[] _expectedSingleStack = { 1 };
        private static readonly int[] _expectedDoubleSingleStack = { 1, 1 };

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

        [Test]
        public async Task NullAndEmptyStackGuards_ThrowOrReturnFalse()
        {
            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var nav = new SceneNavigator(backend);
            var a = new FakeSceneSource("A");

            Assert.Throws<ArgumentNullException>(() => new SceneNavigator((ISceneBackend)null!));
            Assert.Throws<ArgumentNullException>(() => SceneNavigator.Create(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.PushAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.PushAsync(a, (string)null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.ReplaceAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.ResetAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.PopToAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () => await nav.TryPopToAsync(null!));
            Assert.ThrowsAsync<ArgumentNullException>(async () =>
                await NavigationBackCoordinator.TryGoBackAsync(null, null!)
            );

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.ReplaceAsync(a));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopAsync());
            Assert.That(await nav.TryPopAsync(), Is.False);
            Assert.That(await nav.TryPopToAsync(a), Is.False);
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopToAsync(a));
            Assert.That(await nav.TryGoBackAsync(), Is.False);

            await nav.PushAsync(a);
            Assert.That(await nav.TryPopToAsync(a), Is.True);
            await nav.PopToAsync(a);
            Assert.That(nav.Count, Is.EqualTo(1));
        }

        [Test]
        public void PreCanceledToken_ThrowsWithoutInvokingBackend()
        {
            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var nav = new SceneNavigator(backend);
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            Assert.CatchAsync<OperationCanceledException>(async () =>
                await nav.PushAsync(new FakeSceneSource("A"), cts.Token)
            );
            Assert.That(backend.Requests, Is.Empty);
            Assert.That(nav.IsTransitioning, Is.False);
        }

        [Test]
        public async Task Dispose_PreventsFurtherOperations_AndLateCancelUnloadDoesNotFail()
        {
            var pendingLoad = new TaskCompletionSource<ISceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var unloadedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var backend = new FakeSceneBackend((_, _, _) => new ValueTask<ISceneHandle>(pendingLoad.Task));

            var nav = new SceneNavigator(backend);
            using var cts = new CancellationTokenSource();
            var pushTask = nav.PushAsync(new FakeSceneSource("Slow"), cts.Token).AsTask();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await pushTask);

            nav.Dispose();
            nav.Dispose();

            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.PushAsync(new FakeSceneSource("B")));
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.TryPopAsync());
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.TryGoBackAsync());
            Assert.ThrowsAsync<ObjectDisposedException>(async () => await nav.TrimHistoryAsync());

            var lateHandle = new RecordingSceneHandle("Slow", onUnload: () =>
            {
                unloadedSignal.TrySetResult(true);
                return default;
            });
            pendingLoad.TrySetResult(lateHandle);

            var completed = await Task.WhenAny(unloadedSignal.Task, Task.Delay(TimeSpan.FromSeconds(5)));
            Assert.That(completed, Is.SameAs(unloadedSignal.Task));
            Assert.That(lateHandle.IsUnloaded, Is.True);
        }

        [Test]
        public async Task TransitionEvents_SubscriberException_DoesNotDeadlockGate()
        {
            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var nav = new SceneNavigator(backend);
            var throwOnBegin = true;
            nav.IsTransitioningChanged += isTransitioning =>
            {
                if (isTransitioning && throwOnBegin)
                {
                    throw new InvalidOperationException("begin listener failed");
                }
            };

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PushAsync(new FakeSceneSource("A")));
            Assert.That(nav.IsTransitioning, Is.False);
            Assert.That(nav.Count, Is.EqualTo(0));

            throwOnBegin = false;
            var throwOnEnd = true;
            nav.TransitionProgressChanged += progress =>
            {
                if (progress >= 1f && throwOnEnd)
                {
                    throw new InvalidOperationException("end listener failed");
                }
            };

            await nav.PushAsync(new FakeSceneSource("A"));
            Assert.That(nav.IsTransitioning, Is.False);
            Assert.That(nav.Count, Is.EqualTo(1));

            throwOnEnd = false;
            await nav.PushAsync(new FakeSceneSource("B"));
            Assert.That(nav.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task TransitionProgress_IgnoresNaNOutOfRangeAndDecreasingValues()
        {
            var backend = new FakeSceneBackend(
                (source, _, progress) =>
                {
                    progress?.Report(float.NaN);
                    progress?.Report(-0.5f);
                    progress?.Report(0.4f);
                    progress?.Report(0.2f);
                    progress?.Report(float.NaN);
                    progress?.Report(1.5f);
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name));
                }
            );
            using var nav = new SceneNavigator(backend);
            var recorded = new List<float>();
            nav.TransitionProgressChanged += p => recorded.Add(p);

            await nav.PushAsync(new FakeSceneSource("A"));

            Assert.That(recorded, Is.EqualTo(_expectedProgressValues));
            Assert.That(nav.TransitionProgress, Is.EqualTo(1f));
        }

        [Test]
        public async Task OnEnterException_StillNotifiesStackChangedAndAllowsSubsequentTransitions()
        {
            var throwOnEnter = true;
            var log = new List<string>();
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var handler = new StatefulSceneHandler(log, source.Name, onEnterExtra: () =>
                    {
                        if (throwOnEnter)
                            throw new InvalidOperationException("enter boom");
                        return default;
                    });
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name, handler));
                }
            );

            using var nav = new SceneNavigator(backend);
            var stackCounts = new List<int>();
            nav.StackChanged += s => stackCounts.Add(s.Count);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PushAsync(new FakeSceneSource("A")));
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(stackCounts, Is.EqualTo(_expectedSingleStack));
            Assert.That(nav.IsTransitioning, Is.False);

            throwOnEnter = false;
            await nav.ReplaceAsync(new FakeSceneSource("B"));
            Assert.That(nav.Current?.Name, Is.EqualTo("B"));
            Assert.That(stackCounts, Is.EqualTo(_expectedDoubleSingleStack));
        }

        [Test]
        public async Task UnloadFailure_PreservesEntryForUnloadRetryOnly_AndLoadsFreshOnNextPush()
        {
            var failUnloadOnce = true;
            RecordingSceneHandle? firstHandleB = null;
            var bLoadCount = 0;
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    if (source.Name == "B")
                    {
                        bLoadCount++;
                        var isFirst = bLoadCount == 1;
                        var handle = new RecordingSceneHandle(source.Name, onUnload: () =>
                        {
                            if (isFirst && failUnloadOnce)
                            {
                                failUnloadOnce = false;
                                throw new InvalidOperationException("unload failed");
                            }

                            return default;
                        });
                        if (isFirst)
                        {
                            firstHandleB = handle;
                        }

                        return new ValueTask<ISceneHandle>(handle);
                    }

                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name));
                }
            );

            using var nav = new SceneNavigator(backend);
            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");

            await nav.PushAsync(a);
            await nav.PushAsync(b);
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopAsync());

            // Pushing B again loads a fresh handle rather than reusing the exited preserved handle
            var loadsBeforePush = backend.Requests.Count;
            await nav.PushAsync(b);
            Assert.That(backend.Requests.Count, Is.EqualTo(loadsBeforePush + 1));
            Assert.That(firstHandleB!.IsUnloaded, Is.False);

            // TrimHistoryAsync retries unloading the preserved handle
            await nav.TrimHistoryAsync();
            Assert.That(firstHandleB.IsUnloaded, Is.True);
        }

        [Test]
        public async Task TransitionFailure_SubscriberExceptionOnEndTransition_PreservesOriginalExceptionAndNotifiesStackChanged()
        {
            var throwOnEnter = true;
            var log = new List<string>();
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var handler = new StatefulSceneHandler(log, source.Name, onEnterExtra: () =>
                    {
                        if (throwOnEnter)
                            throw new ArgumentOutOfRangeException(nameof(source), "enter failed");
                        return default;
                    });
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name, handler));
                }
            );

            using var nav = new SceneNavigator(backend);
            var stackCounts = new List<int>();
            var throwOnEndEvents = true;
            nav.TransitionProgressChanged += progress =>
            {
                if (throwOnEndEvents && progress <= 0f)
                {
                    throw new InvalidOperationException("progress listener failed");
                }
            };
            nav.IsTransitioningChanged += isTransitioning =>
            {
                if (throwOnEndEvents && !isTransitioning)
                {
                    throw new InvalidOperationException("transitioning listener failed");
                }
            };
            nav.StackChanged += s => stackCounts.Add(s.Count);

            Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await nav.PushAsync(new FakeSceneSource("A")));
            Assert.That(nav.IsTransitioning, Is.False);
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(stackCounts, Is.EqualTo(_expectedSingleStack));

            // Gate must be released; also verify completed == true subscriber throw still notifies StackChanged
            throwOnEnter = false;
            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.ReplaceAsync(new FakeSceneSource("B")));
            Assert.That(nav.IsTransitioning, Is.False);
            Assert.That(nav.Current?.Name, Is.EqualTo("B"));
            Assert.That(stackCounts, Is.EqualTo(_expectedDoubleSingleStack));

            throwOnEndEvents = false;
            await nav.PushAsync(new FakeSceneSource("C"));
            Assert.That(nav.Current?.Name, Is.EqualTo("C"));
        }

        [Test]
        public async Task CancellationDuringLoad_LateProgressReport_IsIgnored()
        {
            var pendingLoad1 = new TaskCompletionSource<ISceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            var pendingLoad2 = new TaskCompletionSource<ISceneHandle>(
                TaskCreationOptions.RunContinuationsAsynchronously
            );
            IProgress<float>? canceledProgress = null;
            var loadCount = 0;

            var backend = new FakeSceneBackend(
                (_, _, progress) =>
                {
                    loadCount++;
                    if (loadCount == 1)
                    {
                        canceledProgress = progress;
                        progress?.Report(0.3f);
                        return new ValueTask<ISceneHandle>(pendingLoad1.Task);
                    }

                    progress?.Report(0.2f);
                    return new ValueTask<ISceneHandle>(pendingLoad2.Task);
                }
            );

            using var nav = new SceneNavigator(backend);
            var progressEvents = new List<float>();
            nav.TransitionProgressChanged += p => progressEvents.Add(p);

            using var cts = new CancellationTokenSource();
            var push1 = nav.PushAsync(new FakeSceneSource("Slow1"), cts.Token).AsTask();
            cts.Cancel();

            Assert.ThrowsAsync<OperationCanceledException>(async () => await push1);
            Assert.That(nav.IsTransitioning, Is.False);
            Assert.That(nav.TransitionProgress, Is.EqualTo(0f));

            progressEvents.Clear();
            canceledProgress!.Report(0.8f);
            Assert.That(nav.TransitionProgress, Is.EqualTo(0f));
            Assert.That(progressEvents, Is.Empty);

            pendingLoad1.TrySetResult(new RecordingSceneHandle("Slow1"));

            var push2 = nav.PushAsync(new FakeSceneSource("Slow2")).AsTask();
            canceledProgress.Report(0.95f);
            Assert.That(nav.TransitionProgress, Is.LessThan(0.9f));

            pendingLoad2.TrySetResult(new RecordingSceneHandle("Slow2"));
            await push2;
            Assert.That(nav.Current?.Name, Is.EqualTo("Slow2"));
            Assert.That(nav.TransitionProgress, Is.EqualTo(1f));
        }

        [Test]
        public async Task NavigationBackCoordinator_SameScreenNavigatorAsCurrentScene_DoesNotInvokeOnBackTwice()
        {
            var screenBackCalls = 0;
            await using var screenNav = ScreenNavigator
                .Create()
                .Add<DummyRoute>(() =>
                    new DummyScreen(() =>
                    {
                        screenBackCalls++;
                        return BackHandling.Propagate;
                    })
                )
                .Build();
            await screenNav.PushAsync(new DummyRoute());

            var backend = new FakeSceneBackend(
                (source, _, _) =>
                    new ValueTask<ISceneHandle>(
                        new RecordingSceneHandle(source.Name, screenNavigator: source.Name == "B" ? screenNav : null)
                    )
            );
            using var sceneNav = new SceneNavigator(backend);
            await sceneNav.PushAsync(new FakeSceneSource("A"));
            await sceneNav.PushAsync(new FakeSceneSource("B"));

            Assert.That(await NavigationBackCoordinator.TryGoBackAsync(screenNav, sceneNav), Is.True);
            Assert.That(screenBackCalls, Is.EqualTo(1));
            Assert.That(sceneNav.Current?.Name, Is.EqualTo("A"));
        }

        [Test]
        public async Task CancellationDuringLoad_LateLoadException_ReleasesGate()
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

            pendingLoad.TrySetException(new InvalidOperationException("late load failed"));

            await nav.PushAsync(new FakeSceneSource("Fast"));
            Assert.That(nav.Current?.Name, Is.EqualTo("Fast"));
        }

        [Test]
        public async Task WithPhysicsModeNone_OverridesDefaultPhysicsMode()
        {
            var backend = new FakeSceneBackend(
                (source, _, _) => new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name))
            );
            using var nav = SceneNavigator
                .Create(backend)
                .WithDefaultPhysicsMode(ScenePhysicsMode.Physics3D)
                .WithDefaultPriority(10)
                .Build();

            await nav.To(new FakeSceneSource("A")).WithPhysicsMode(ScenePhysicsMode.None).WithPriority(5).PushAsync();
            await nav.To(new FakeSceneSource("B")).WithPriority(7).PushAsync();

            Assert.That(backend.Requests[0].Request.Options.PhysicsMode, Is.EqualTo(ScenePhysicsMode.None));
            Assert.That(backend.Requests[0].Request.Options.Priority, Is.EqualTo(5));
            Assert.That(backend.Requests[1].Request.Options.PhysicsMode, Is.EqualTo(ScenePhysicsMode.Physics3D));
            Assert.That(backend.Requests[1].Request.Options.Priority, Is.EqualTo(7));
        }

        [Test]
        public void SceneLoadRequest_InvalidArguments_ThrowArgumentException()
        {
            Assert.Throws<ArgumentException>(() => _ = new SceneLoadRequest(default, null, typeof(string)));
            Assert.Throws<ArgumentException>(() => _ = new SceneLoadRequest(default, 123, typeof(string)));

            var validBase = new SceneLoadRequest(default, "ok", typeof(object));
            Assert.That(validBase.ArgumentType, Is.EqualTo(typeof(object)));

            var validInferred = new SceneLoadRequest(default, "ok");
            Assert.That(validInferred.ArgumentType, Is.EqualTo(typeof(string)));

            var validEmpty = new SceneLoadRequest(default);
            Assert.That(validEmpty.HasArgument, Is.False);
            Assert.That(validEmpty.ArgumentType, Is.Null);
        }

        [Test]
        public async Task PopToAsync_UnloadFailure_ActivatesTargetAndRemovesIntermediateEntries()
        {
            var failUnloadC = true;
            RecordingSceneHandle? handleAOnReturn = null;
            RecordingSceneHandle? handleC = null;
            var aLoads = 0;

            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    if (source.Name == "A")
                    {
                        aLoads++;
                        var handle = new RecordingSceneHandle(source.Name);
                        if (aLoads == 2)
                        {
                            handleAOnReturn = handle;
                        }

                        return new ValueTask<ISceneHandle>(handle);
                    }

                    if (source.Name == "C")
                    {
                        handleC = new RecordingSceneHandle(source.Name, onUnload: () =>
                        {
                            if (failUnloadC)
                            {
                                failUnloadC = false;
                                throw new InvalidOperationException("unload C failed");
                            }

                            return default;
                        });
                        return new ValueTask<ISceneHandle>(handleC);
                    }

                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name));
                }
            );

            using var nav = new SceneNavigator(backend);
            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");
            var c = new FakeSceneSource("C");

            await nav.PushAsync(a);
            await nav.PushAsync(b);
            await nav.PushAsync(c);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await nav.PopToAsync(a));
            Assert.That(nav.Count, Is.EqualTo(1));
            Assert.That(nav.Current, Is.EqualTo(a));
            Assert.That(handleAOnReturn!.ActivateCount, Is.EqualTo(1));

            await nav.TrimHistoryAsync();
            Assert.That(handleC!.IsUnloaded, Is.True);
        }

        [Test]
        public async Task TryGoBackAsync_ReentrantNavigationInsideOnBack_ThrowsInvalidOperationException()
        {
            SceneNavigator? nav = null;
            var log = new List<string>();
            var backend = new FakeSceneBackend(
                (source, _, _) =>
                {
                    var handler = new StatefulSceneHandler(log, source.Name, onBack: () =>
                    {
                        Assert.ThrowsAsync<InvalidOperationException>(async () =>
                            await nav!.PushAsync(new FakeSceneSource("Nested"))
                        );
                        return BackHandling.Handled;
                    });
                    return new ValueTask<ISceneHandle>(new RecordingSceneHandle(source.Name, handler));
                }
            );

            nav = new SceneNavigator(backend);
            using (nav)
            {
                await nav.PushAsync(new FakeSceneSource("A"));
                Assert.That(await nav.TryGoBackAsync(), Is.True);
            }
        }

        [Test]
        public void ValueTypes_EqualityAndDefaultRequestGuard()
        {
            var opt1 = new SceneLoadOptions { PhysicsMode = ScenePhysicsMode.Physics2D, Priority = 10 };
            var opt2 = default(SceneLoadOptions).WithPhysicsMode(ScenePhysicsMode.Physics2D).WithPriority(10);
            var opt3 = opt1.WithPriority(20);

            Assert.That(opt1, Is.EqualTo(opt2));
            Assert.That(opt1 == opt2, Is.True);
            Assert.That(opt1 != opt3, Is.True);
            Assert.That(opt1.GetHashCode(), Is.EqualTo(opt2.GetHashCode()));

            var req1 = new SceneLoadRequest(opt1, 123, typeof(int));
            var req2 = new SceneLoadRequest(opt2, 123, typeof(int));
            var req3 = new SceneLoadRequest(opt1, 456, typeof(int));

            Assert.That(req1.HasArgument, Is.True);
            Assert.That(req1, Is.EqualTo(req2));
            Assert.That(req1 == req2, Is.True);
            Assert.That(req1 != req3, Is.True);
            Assert.That(req1.GetHashCode(), Is.EqualTo(req2.GetHashCode()));

            var a = new FakeSceneSource("A");
            var b = new FakeSceneSource("B");
            var ev1 = new SceneTransitionEvent(NavigationMode.Push, a, b, 2);
            var ev2 = new SceneTransitionEvent(
                NavigationMode.Push,
                new FakeSceneSource("A"),
                new FakeSceneSource("B"),
                2
            );
            Assert.That(ev1, Is.EqualTo(ev2));
            Assert.That(ev1.GetHashCode(), Is.EqualTo(ev2.GetHashCode()));

            SceneTransitionRequest uninitialized = default;
            Assert.Throws<InvalidOperationException>(() => uninitialized.WithArgument("x"));
            Assert.Throws<InvalidOperationException>(() => uninitialized.WithPhysicsMode(ScenePhysicsMode.Physics3D));
            Assert.Throws<InvalidOperationException>(() => uninitialized.WithPriority(1));
            Assert.Throws<InvalidOperationException>(() => uninitialized.WithOptions(opt1));
            Assert.ThrowsAsync<InvalidOperationException>(async () => await uninitialized.PushAsync());
            Assert.ThrowsAsync<InvalidOperationException>(async () => await uninitialized.ReplaceAsync());
            Assert.ThrowsAsync<InvalidOperationException>(async () => await uninitialized.ResetAsync());
        }
    }
}
