using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine.SceneManagement;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneLoaderTests
    {
        private sealed class FakeSceneSource : SceneSource
        {
            private readonly Func<SceneLoadOptions, IProgress<float>?, CancellationToken, UniTask<SceneHandle>> _loadAsync;

            public FakeSceneSource(string name, Func<SceneLoadOptions, IProgress<float>?, CancellationToken, UniTask<SceneHandle>> loadAsync)
            {
                Name = name;
                _loadAsync = loadAsync;
            }

            public override string Name { get; }

            protected internal override UniTask<SceneHandle> LoadCoreAsync(LocalPhysicsMode localPhysicsMode, int? priority, IProgress<float>? progress, CancellationToken cancellationToken) => _loadAsync(new SceneLoadOptions { LocalPhysicsMode = localPhysicsMode, Priority = priority }, progress, cancellationToken);
        }

        private sealed class NoopInstaller : IInstaller
        {
            public void Install(IContainerBuilder builder) { }
        }

        private sealed class RecordingAsyncCleanup : IUniTaskAsyncDisposable
        {
            private readonly string _name;
            private readonly List<string> _log;
            private readonly UniTaskCompletionSource? _gate;

            public RecordingAsyncCleanup(string name, List<string> log, UniTaskCompletionSource? gate = null)
            {
                _name = name;
                _log = log;
                _gate = gate;
            }

            public async UniTask DisposeAsync()
            {
                _log.Add($"cleanup-start:{_name}");
                if (_gate is not null)
                {
                    await _gate.Task;
                }

                _log.Add($"cleanup-end:{_name}");
            }
        }

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void SceneHandle_UnloadAsync_IsIdempotentAcrossStructCopies()
        {
            var unloadCount = 0;
            var handle = new SceneHandle(default, () =>
            {
                unloadCount++;
                return UniTask.CompletedTask;
            });
            var copy = handle;

            Assert.IsFalse(handle.IsUnloaded);

            Run(handle.UnloadAsync());
            Run(handle.UnloadAsync());
            Run(copy.DisposeAsync());

            Assert.AreEqual(1, unloadCount);
            Assert.IsTrue(handle.IsUnloaded);
            Assert.IsTrue(copy.IsUnloaded);
        }

        [Test]
        public void SceneHandle_WhenUnloadFails_CanBeRetried()
        {
            var shouldFail = true;
            var unloadCount = 0;
            var handle = new SceneHandle(default, () =>
            {
                unloadCount++;
                if (shouldFail)
                {
                    throw new SceneLoadException("unload failed (injected)");
                }

                return UniTask.CompletedTask;
            });

            Assert.Throws<SceneLoadException>(() => Run(handle.UnloadAsync()));
            Assert.IsFalse(handle.IsUnloaded);
            Assert.AreEqual(1, unloadCount);

            shouldFail = false;
            Run(handle.UnloadAsync());

            Assert.IsTrue(handle.IsUnloaded);
            Assert.AreEqual(2, unloadCount);
        }

        [Test]
        public void LoadAsync_WithInstaller_SerializesThroughScopeGate()
        {
            var gate = new SceneScopeGate();
            var loader = new SceneLoader(gate);
            var firstCompletion = new UniTaskCompletionSource<SceneHandle>();
            var secondStarted = false;

            var firstScene = new FakeSceneSource("First", (_, _, _) => firstCompletion.Task);
            var secondScene = new FakeSceneSource("Second", (_, _, _) =>
            {
                secondStarted = true;
                return UniTask.FromResult(new SceneHandle(default, () => UniTask.CompletedTask));
            });

            var firstTask = loader.LoadAsync(firstScene, new SceneLoadOptions { Installer = new NoopInstaller() });
            var secondTask = loader.LoadAsync(secondScene, new SceneLoadOptions { Installer = new NoopInstaller() });

            Assert.IsFalse(secondStarted);

            firstCompletion.TrySetResult(new SceneHandle(default, () => UniTask.CompletedTask));

            Run(firstTask);
            Run(secondTask);

            Assert.IsTrue(secondStarted);
        }

        [Test]
        public void LoadAsync_WithoutScopeOrInstaller_RunsConcurrentlyWithoutBlockingOnScopeGate()
        {
            var gate = new SceneScopeGate();
            var loader = new SceneLoader(gate);
            var firstCompletion = new UniTaskCompletionSource<SceneHandle>();
            var secondStarted = false;

            var scopedScene = new FakeSceneSource("Scoped", (_, _, _) => firstCompletion.Task);
            var plainChunkScene = new FakeSceneSource("PlainChunk", (_, _, _) =>
            {
                secondStarted = true;
                return UniTask.FromResult(new SceneHandle(default, () => UniTask.CompletedTask));
            });

            var scopedTask = loader.LoadAsync(scopedScene, new SceneLoadOptions { Installer = new NoopInstaller() });
            var plainHandle = Run(loader.LoadAsync(plainChunkScene));

            Assert.IsTrue(secondStarted);
            Assert.IsFalse(plainHandle.IsUnloaded);

            firstCompletion.TrySetResult(new SceneHandle(default, () => UniTask.CompletedTask));
            Run(scopedTask);
        }

        [Test]
        public void LoadAsync_WhenCanceledBeforeCompletion_UnloadsCompletedSceneAndReleasesScopeGate()
        {
            var gate = new SceneScopeGate();
            var loader = new SceneLoader(gate);
            var completion = new UniTaskCompletionSource<SceneHandle>();
            var unloaded = false;
            var secondStarted = false;

            var canceledScene = new FakeSceneSource("Canceled", (_, _, _) => completion.Task);
            var nextScene = new FakeSceneSource("Next", (_, _, _) =>
            {
                secondStarted = true;
                return UniTask.FromResult(new SceneHandle(default, () => UniTask.CompletedTask));
            });

            using var cts = new CancellationTokenSource();
            var canceledTask = loader.LoadAsync(canceledScene, new SceneLoadOptions { Installer = new NoopInstaller() }, cancellationToken: cts.Token);
            var nextTask = loader.LoadAsync(nextScene, new SceneLoadOptions { Installer = new NoopInstaller() });

            cts.Cancel();
            Assert.Throws<OperationCanceledException>(() => Run(canceledTask));
            Assert.IsFalse(secondStarted);

            completion.TrySetResult(new SceneHandle(default, () =>
                {
                    unloaded = true;
                    return UniTask.CompletedTask;
                }));

            Run(nextTask);

            Assert.IsTrue(unloaded);
            Assert.IsTrue(secondStarted);
        }

        [Test]
        public void LoadAsync_ForwardsSceneLoadOptions()
        {
            SceneLoadOptions received = default;
            var scene = new FakeSceneSource("OptionsScene", (options, _, _) =>
            {
                received = options;
                return UniTask.FromResult(new SceneHandle(default, () => UniTask.CompletedTask));
            });
            var loader = new SceneLoader(new SceneScopeGate());
            var expected = new SceneLoadOptions { LocalPhysicsMode = LocalPhysicsMode.Physics3D, Priority = 50 };

            Run(loader.LoadAsync(scene, options: expected));

            Assert.AreEqual(expected, received);
        }

        [Test]
        public void AdditiveLoad_InsideEnterAndExitCallbacks_DoesNotDeadlockWithTransitionGate()
        {
            var sharedScopeGate = new SceneScopeGate();
            var additiveLoader = new SceneLoader(sharedScopeGate);
            var fakeLoader = new FakeSceneLoader();
            var entryA = new FakeSceneHandler();
            var entryB = new FakeSceneHandler();
            var sceneA = SceneSource.FromPath("FakeA");
            var sceneB = SceneSource.FromPath("FakeB");
            fakeLoader.Register(sceneA, entryA).Register(sceneB, entryB);

            var chunkLoadedInEnter = false;
            var chunkUnloadedInExit = false;
            SceneHandle? chunkHandle = null;
            var chunkScene = new FakeSceneSource("Chunk01", (_, _, _) =>
            {
                chunkLoadedInEnter = true;
                return UniTask.FromResult(new SceneHandle(default, () =>
                    {
                        chunkUnloadedInExit = true;
                        return UniTask.CompletedTask;
                    }));
            });

            entryA.EnterHook = async () =>
            {
                chunkHandle = await additiveLoader.LoadAsync(chunkScene, new SceneLoadOptions { Installer = new NoopInstaller() });
            };
            entryA.ExitHook = async () =>
            {
                await chunkHandle!.UnloadAsync();
            };

            using var navigator = new SceneNavigator(fakeLoader);
            Run(navigator.ResetAsync(sceneA));
            Assert.IsTrue(chunkLoadedInEnter);
            Assert.IsFalse(chunkUnloadedInExit);

            Run(navigator.PushAsync(sceneB));
            Assert.IsTrue(chunkUnloadedInExit);
        }

        [Test]
        public void ExitEntry_AwaitsRegisteredAsyncCleanupsInLifoOrderBeforeSceneUnload()
        {
            var log = new List<string>();
            var cleanupGate = new UniTaskCompletionSource();
            var fakeLoader = new FakeSceneLoader();
            var entryA = new FakeSceneHandler();
            var entryB = new FakeSceneHandler();
            var sceneA = SceneSource.FromPath("FakeA");
            var sceneB = SceneSource.FromPath("FakeB");

            fakeLoader.Register(sceneA, entryA).Register(sceneB, entryB);
            fakeLoader.RegisterAsyncCleanup(sceneA, new RecordingAsyncCleanup("first", log));
            fakeLoader.RegisterAsyncCleanup(sceneA, new RecordingAsyncCleanup("second", log, cleanupGate));

            entryA.ExitHook = () =>
            {
                log.Add("entrypoint-exit");
                return UniTask.CompletedTask;
            };

            using var navigator = new SceneNavigator(fakeLoader);
            Run(navigator.ResetAsync(sceneA));

            var loadedA = fakeLoader.FindLoaded(sceneA);
            Assert.NotNull(loadedA);

            var pushTask = navigator.PushAsync(sceneB);

            Assert.IsFalse(loadedA!.Unloaded);
            Assert.AreEqual(new[] { "entrypoint-exit", "cleanup-start:second" }, log.ToArray());

            cleanupGate.TrySetResult();
            Run(pushTask);

            Assert.IsTrue(loadedA.Unloaded);
            Assert.AreEqual(new[] { "entrypoint-exit", "cleanup-start:second", "cleanup-end:second", "cleanup-start:first", "cleanup-end:first" }, log.ToArray());
        }

        [Test]
        public void SceneNavigator_CanGoBack_ReflectsStackCount()
        {
            var fakeLoader = new FakeSceneLoader();
            var sceneA = SceneSource.FromPath("FakeA");
            var sceneB = SceneSource.FromPath("FakeB");
            fakeLoader.Register(sceneA).Register(sceneB);

            using var navigator = new SceneNavigator(fakeLoader);

            Assert.IsFalse(navigator.CanGoBack);
            Assert.AreEqual(0, navigator.Count);

            Run(navigator.ResetAsync(sceneA));
            Assert.IsFalse(navigator.CanGoBack);
            Assert.AreEqual(1, navigator.Count);

            Run(navigator.PushAsync(sceneB));
            Assert.IsTrue(navigator.CanGoBack);
            Assert.AreEqual(2, navigator.Count);

            Run(navigator.PopAsync());
            Assert.IsFalse(navigator.CanGoBack);
            Assert.AreEqual(1, navigator.Count);
        }
    }
}
