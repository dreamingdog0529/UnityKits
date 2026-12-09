using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Navigation.Unity;
using UnityKits.Navigation.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.EditMode.VContainer
{
    public sealed class NavigationVContainerEditModeTests
    {
        private sealed class FakeSceneSource : SceneSource
        {
            public FakeSceneSource(string name) => Name = name;

            public override string Name { get; }
        }

        private sealed class ControllableUnitySceneSource : UnitySceneSource
        {
            private readonly Func<Task<UnitySceneHandle>> _loadFactory;

            public ControllableUnitySceneSource(string name, Func<Task<UnitySceneHandle>> loadFactory)
            {
                Name = name;
                _loadFactory = loadFactory;
            }

            public override string Name { get; }

            public int LoadStartCount { get; private set; }

            protected internal override ValueTask<UnitySceneHandle> LoadUnityAsync(
                LocalPhysicsMode localPhysicsMode,
                int? priority,
                IProgress<float>? progress,
                CancellationToken cancellationToken
            )
            {
                LoadStartCount++;
                return new ValueTask<UnitySceneHandle>(_loadFactory());
            }
        }

        private sealed class FakeHandle : ISceneHandle
        {
            public FakeHandle(string name) => Name = name;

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
            ) => new(new FakeHandle(source.Name));
        }

        private sealed class SampleRoute : ScreenRoute { }

        private sealed class SampleScreen : Screen<SampleRoute> { }

        private sealed class SampleScreenScope : ScreenLifetimeScope<SampleRoute, SampleScreen> { }

        private sealed class ThrowingScreenScope : ScreenLifetimeScope<SampleRoute, SampleScreen>
        {
            protected override void ConfigureScreen(IContainerBuilder builder)
            {
                throw new InvalidOperationException("scope configure failed");
            }
        }

        private sealed class FakeAsyncCleanup : IAsyncDisposable
        {
            public bool IsDisposed { get; private set; }

            public ValueTask DisposeAsync()
            {
                IsDisposed = true;
                return default;
            }
        }

        private sealed class SampleSceneScope : SceneLifetimeScope
        {
            public ScreenLifetimeScope? ScreenTemplate { get; set; }

            public FakeAsyncCleanup? FactoryCleanup { get; set; }

            protected override void ConfigureScene(IContainerBuilder builder)
            {
                if (ScreenTemplate != null)
                {
                    RegisterScreens(builder, new[] { ScreenTemplate });
                }

                builder.Register<FakeAsyncCleanup>(Lifetime.Singleton);
                RegisterAsyncCleanup<FakeAsyncCleanup>(builder);
                if (FactoryCleanup is not null)
                {
                    RegisterAsyncCleanup(builder, _ => FactoryCleanup);
                }
            }
        }

        [Test]
        public void RegisterNavigation_ResolvesSceneNavigator_AndValidatesArguments()
        {
            var builder = new ContainerBuilder();
            Assert.Throws<ArgumentNullException>(() =>
                ((IContainerBuilder)null!).RegisterNavigation(new FakeBackend())
            );
            Assert.Throws<ArgumentNullException>(() => builder.RegisterNavigation((ISceneBackend)null!));
            Assert.Throws<ArgumentNullException>(() => builder.RegisterNavigation((LifetimeScope)null!));

            builder.RegisterNavigation(new FakeBackend());
            using var container = builder.Build();

            var nav = container.Resolve<ISceneNavigator>();
            Assert.That(nav, Is.Not.Null);
            nav.PushAsync(new FakeSceneSource("Boot")).AsTask().GetAwaiter().GetResult();
            Assert.That(nav.Current?.Name, Is.EqualTo("Boot"));
        }

        [Test]
        public void ScreenLifetimeScope_FromScope_CreatesAndDestroysClone()
        {
            Assert.Throws<ArgumentNullException>(() => ScreenRegistrationVContainerExtensions.FromScope(null!));

            var templateGo = new GameObject("TemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<SampleScreenScope>();
            var beforeCount = UnityEngine
                .Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include)
                .Length;
            try
            {
                var nav = ScreenNavigator.Create().AddScope(template).Build();
                nav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(1));
                var duringCount = UnityEngine
                    .Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include)
                    .Length;
                Assert.That(duringCount, Is.EqualTo(beforeCount + 1));

                nav.DisposeAsync().AsTask().GetAwaiter().GetResult();
                Assert.That(nav.Count, Is.EqualTo(0));
                var afterCount = UnityEngine
                    .Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include)
                    .Length;
                Assert.That(afterCount, Is.EqualTo(beforeCount));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }

        [Test]
        public void ScreenLifetimeScope_BuildFailure_DestroysCloneWithoutLeak()
        {
            var templateGo = new GameObject("ThrowingTemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<ThrowingScreenScope>();
            var beforeCount = UnityEngine
                .Object.FindObjectsByType<ThrowingScreenScope>(FindObjectsInactive.Include)
                .Length;
            try
            {
                var nav = ScreenNavigator.Create().AddScope(template).Build();
                try
                {
                    Assert.Throws<InvalidOperationException>(() =>
                        nav.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult()
                    );
                    var afterCount = UnityEngine
                        .Object.FindObjectsByType<ThrowingScreenScope>(FindObjectsInactive.Include)
                        .Length;
                    Assert.That(afterCount, Is.EqualTo(beforeCount));
                }
                finally
                {
                    nav.DisposeAsync().AsTask().GetAwaiter().GetResult();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }

        [Test]
        public void SceneLifetimeScope_RegisterScreensAndAsyncCleanup_ResolvesNavigatorAndCleanups()
        {
            var templateGo = new GameObject("SceneTemplateScreen");
            templateGo.SetActive(false);
            var template = templateGo.AddComponent<SampleScreenScope>();
            var sceneGo = new GameObject("SampleSceneScope");
            sceneGo.SetActive(false);
            var sceneScope = sceneGo.AddComponent<SampleSceneScope>();
            var factoryCleanup = new FakeAsyncCleanup();
            sceneScope.ScreenTemplate = template;
            sceneScope.FactoryCleanup = factoryCleanup;

            var beforeCount = UnityEngine
                .Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include)
                .Length;
            try
            {
                sceneScope.Build();

                var screenNav = sceneScope.ScreenNavigator;
                Assert.That(screenNav, Is.Not.Null);
                screenNav!.PushAsync(new SampleRoute()).AsTask().GetAwaiter().GetResult();
                Assert.That(screenNav.Count, Is.EqualTo(1));
                Assert.That(
                    UnityEngine.Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include).Length,
                    Is.EqualTo(beforeCount + 1)
                );

                ((IAsyncDisposable)screenNav).DisposeAsync().AsTask().GetAwaiter().GetResult();
                Assert.That(screenNav.Count, Is.EqualTo(0));
                Assert.That(
                    UnityEngine.Object.FindObjectsByType<SampleScreenScope>(FindObjectsInactive.Include).Length,
                    Is.EqualTo(beforeCount)
                );

                var cleanups = sceneScope.AsyncCleanups;
                Assert.That(cleanups.Count, Is.EqualTo(2));
                Assert.That(cleanups[0], Is.SameAs(sceneScope.Container.Resolve<FakeAsyncCleanup>()));
                Assert.That(cleanups[1], Is.SameAs(factoryCleanup));
                Assert.That(sceneScope.AsyncCleanups, Is.SameAs(cleanups));

                for (var i = 0; i < cleanups.Count; i++)
                {
                    cleanups[i].DisposeAsync().AsTask().GetAwaiter().GetResult();
                }

                Assert.That(((FakeAsyncCleanup)cleanups[0]).IsDisposed, Is.True);
                Assert.That(factoryCleanup.IsDisposed, Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(sceneGo);
                UnityEngine.Object.DestroyImmediate(templateGo);
            }
        }

        [Test]
        public void VContainerSceneBackend_GuardsNullNonUnityAndPreCanceled()
        {
            var backend = new VContainerSceneBackend();
            Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.LoadAsync(null!, default));
            Assert.ThrowsAsync<ArgumentException>(async () =>
                await backend.LoadAsync(new FakeSceneSource("NonUnity"), default)
            );

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await backend.LoadAsync(
                    UnitySceneSource.FromPath("Assets/Scenes/Missing.unity"),
                    default,
                    cancellationToken: cts.Token
                )
            );
        }

        private static IEnumerator RunAsync(Func<Task> body)
        {
            var task = body();
            while (!task.IsCompleted)
            {
                yield return null;
            }

            if (task.IsFaulted && task.Exception is not null)
            {
                ExceptionDispatchInfo.Capture(task.Exception.GetBaseException()).Throw();
            }

            if (task.IsCanceled)
            {
                Assert.Fail("Async test task was canceled unexpectedly.");
            }
        }

        [UnityTest]
        public IEnumerator VContainerSceneBackend_SerializesConcurrentLoads() =>
            RunAsync(async () =>
            {
                var gate = new SceneScopeGate();
                var backend = new VContainerSceneBackend(parentScope: null, gate);

                var load1Tcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var load2Tcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var load2Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var source1 = new ControllableUnitySceneSource("Scene1", () => load1Tcs.Task);
                var source2 = new ControllableUnitySceneSource("Scene2", () =>
                {
                    load2Started.TrySetResult(true);
                    return load2Tcs.Task;
                });

                var task1 = backend.LoadAsync(source1, default).AsTask();
                var task2 = backend.LoadAsync(source2, default).AsTask();

                Assert.That(source1.LoadStartCount, Is.EqualTo(1));
                Assert.That(source2.LoadStartCount, Is.EqualTo(0));

                load1Tcs.SetResult(new UnitySceneHandle(default, () => default));
                await task1;
                await load2Started.Task;

                Assert.That(source2.LoadStartCount, Is.EqualTo(1));

                load2Tcs.SetResult(new UnitySceneHandle(default, () => default));
                await task2;
            });

        private static async Task AssertThrowsAsync<TException>(Func<Task> action)
            where TException : Exception
        {
            try
            {
                await action();
            }
            catch (TException)
            {
                return;
            }

            Assert.Fail($"Expected exception {typeof(TException).Name} was not thrown.");
        }

        [UnityTest]
        public IEnumerator VContainerSceneBackend_ReleasesGateWhenLoadThrows() =>
            RunAsync(async () =>
            {
                var gate = new SceneScopeGate();
                var backend = new VContainerSceneBackend(parentScope: null, gate);

                var syncThrowSource = new ControllableUnitySceneSource("SyncThrow", () =>
                    throw new InvalidOperationException("sync load failure")
                );
                await AssertThrowsAsync<InvalidOperationException>(async () =>
                    await backend.LoadAsync(syncThrowSource, default)
                );

                var asyncThrowSource = new ControllableUnitySceneSource("AsyncThrow", () =>
                    Task.FromException<UnitySceneHandle>(new InvalidOperationException("async load failure"))
                );
                await AssertThrowsAsync<InvalidOperationException>(async () =>
                    await backend.LoadAsync(asyncThrowSource, default)
                );

                var recoverySource = new ControllableUnitySceneSource("Recovery", () =>
                    Task.FromResult(new UnitySceneHandle(default, () => default))
                );
                var handle = await backend.LoadAsync(recoverySource, default);
                Assert.That(handle, Is.Not.Null);
                Assert.That(recoverySource.LoadStartCount, Is.EqualTo(1));
            });

        [UnityTest]
        public IEnumerator VContainerSceneBackend_DefersGateReleaseUntilCanceledLoadCompletes() =>
            RunAsync(async () =>
            {
                var gate = new SceneScopeGate();
                var backend = new VContainerSceneBackend(parentScope: null, gate);

                var load1Tcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var load2Tcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var load2Started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var unloaded1 = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var source1 = new ControllableUnitySceneSource("CanceledScene", () => load1Tcs.Task);
                var source2 = new ControllableUnitySceneSource("QueuedScene", () =>
                {
                    load2Started.TrySetResult(true);
                    return load2Tcs.Task;
                });

                using var cts = new CancellationTokenSource();
                var task1 = backend.LoadAsync(source1, default, cancellationToken: cts.Token).AsTask();
                Assert.That(source1.LoadStartCount, Is.EqualTo(1));

                cts.Cancel();
                await AssertThrowsAsync<OperationCanceledException>(async () => await task1);

                var task2 = backend.LoadAsync(source2, default).AsTask();
                Assert.That(source2.LoadStartCount, Is.EqualTo(0));

                load1Tcs.SetResult(new UnitySceneHandle(default, () =>
                    {
                        unloaded1.TrySetResult(true);
                        return default;
                    }));

                await unloaded1.Task;
                await load2Started.Task;
                Assert.That(source2.LoadStartCount, Is.EqualTo(1));

                load2Tcs.SetResult(new UnitySceneHandle(default, () => default));
                await task2;
            });

        [UnityTest]
        public IEnumerator VContainerSceneBackend_IgnoresStaleReleaseAfterGateReset() =>
            RunAsync(async () =>
            {
                var gate = new SceneScopeGate();
                var backend = new VContainerSceneBackend(parentScope: null, gate);

                var staleTcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var staleUnloaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var activeTcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var queuedTcs = new TaskCompletionSource<UnitySceneHandle>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                var queuedStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var staleSource = new ControllableUnitySceneSource("Stale", () => staleTcs.Task);
                var activeSource = new ControllableUnitySceneSource("Active", () => activeTcs.Task);
                var queuedSource = new ControllableUnitySceneSource("Queued", () =>
                {
                    queuedStarted.TrySetResult(true);
                    return queuedTcs.Task;
                });

                using var cts = new CancellationTokenSource();
                var staleTask = backend.LoadAsync(staleSource, default, cancellationToken: cts.Token).AsTask();
                cts.Cancel();
                await AssertThrowsAsync<OperationCanceledException>(async () => await staleTask);

                gate.Reset();

                var activeTask = backend.LoadAsync(activeSource, default).AsTask();
                var queuedTask = backend.LoadAsync(queuedSource, default).AsTask();
                Assert.That(activeSource.LoadStartCount, Is.EqualTo(1));
                Assert.That(queuedSource.LoadStartCount, Is.EqualTo(0));

                staleTcs.SetResult(new UnitySceneHandle(default, () =>
                    {
                        staleUnloaded.TrySetResult(true);
                        return default;
                    }));
                await staleUnloaded.Task;

                Assert.That(queuedSource.LoadStartCount, Is.EqualTo(0));

                activeTcs.SetResult(new UnitySceneHandle(default, () => default));
                await activeTask;
                await queuedStarted.Task;
                Assert.That(queuedSource.LoadStartCount, Is.EqualTo(1));

                queuedTcs.SetResult(new UnitySceneHandle(default, () => default));
                await queuedTask;
            });
    }
}
