using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.TestTools;
using UnityKits.Navigation.Addressables;
using UnityKits.Navigation.Unity;

namespace UnityKits.Navigation.Tests
{
    public sealed class NavigationUnityEditModeTests
    {
        private sealed class NonUnitySceneSource : SceneSource
        {
            public override string Name => "NonUnity";
        }

        private sealed class DummyAsyncDisposable : IAsyncDisposable
        {
            public ValueTask DisposeAsync() => default;
        }

        private sealed class FakeUnitySceneContent : IUnitySceneContent
        {
            public FakeUnitySceneContent(
                SceneHandler? handler = null,
                IScreenNavigator? screenNavigator = null,
                IReadOnlyList<IAsyncDisposable>? asyncCleanups = null
            )
            {
                Handler = handler;
                ScreenNavigator = screenNavigator;
                AsyncCleanups = asyncCleanups ?? Array.Empty<IAsyncDisposable>();
            }

            public SceneHandler? Handler { get; }

            public IScreenNavigator? ScreenNavigator { get; }

            public IReadOnlyList<IAsyncDisposable> AsyncCleanups { get; }
        }

        [Test]
        public void BuiltinSceneSource_ValidationAndEquality()
        {
            Assert.Throws<ArgumentNullException>(() => new BuiltinSceneSource(null!));
            Assert.Throws<ArgumentException>(() => new BuiltinSceneSource("  "));

            var a1 = UnitySceneSource.FromPath("Assets/Scenes/TestSceneA.unity");
            var a2 = new BuiltinSceneSource("Assets/Scenes/TestSceneA.unity");
            var b = UnitySceneSource.FromPath("Assets/Scenes/TestSceneB.unity");

            Assert.That(a1.Name, Is.EqualTo("TestSceneA"));
            Assert.That(a1, Is.EqualTo(a2));
            Assert.That(a1.GetHashCode(), Is.EqualTo(a2.GetHashCode()));
            Assert.That(a1, Is.Not.EqualTo(b));
        }

        [Test]
        public void AddressableSceneSource_ValidationAndEquality()
        {
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((string)null!));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(""));
            Assert.Throws<ArgumentNullException>(() => new AddressableSceneSource((AssetReference)null!));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(new AssetReference()));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(new AssetReference("")));
            Assert.Throws<ArgumentException>(() => new AddressableSceneSource(new AssetReference("   ")));

            var s1 = AddressableSceneSource.FromAddress("scenes/title");
            var s2 = new AddressableSceneSource("scenes/title");
            var s3 = AddressableSceneSource.FromAddress("scenes/game");

            Assert.That(s1.Name, Is.EqualTo("scenes/title"));
            Assert.That(s1, Is.EqualTo(s2));
            Assert.That(s1.GetHashCode(), Is.EqualTo(s2.GetHashCode()));
            Assert.That(s1, Is.Not.EqualTo(s3));
        }

        [Test]
        public void GameObjectScreenPresentation_ControlsActiveAndBlocker()
        {
            Assert.Throws<ArgumentNullException>(() => new GameObjectScreenPresentation(null!));

            var root = new GameObject("ScreenRoot");
            var blocker = new GameObject("InputBlocker");
            try
            {
                root.SetActive(false);
                blocker.SetActive(false);

                var presentation = new GameObjectScreenPresentation(root, blocker);
                presentation.ShowAsync().GetAwaiter().GetResult();
                Assert.That(root.activeSelf, Is.True);

                presentation.SetInputBlocked(true);
                Assert.That(blocker.activeSelf, Is.True);

                presentation.SetInputBlocked(false);
                Assert.That(blocker.activeSelf, Is.False);

                presentation.HideAsync().GetAwaiter().GetResult();
                Assert.That(root.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(blocker);
            }
        }

        [Test]
        public void UnitySceneHandle_ConcurrentUnloadWaitsForCompletion_AndRetriesAfterFailure()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var unloadCalls = 0;
            var handle = new UnitySceneHandle(default, async () =>
            {
                unloadCalls++;
                await gate.Task.ConfigureAwait(false);
            });

            var first = handle.UnloadAsync().AsTask();
            var second = handle.UnloadAsync().AsTask();

            Assert.That(first.IsCompleted, Is.False);
            Assert.That(second.IsCompleted, Is.False);
            Assert.That(unloadCalls, Is.EqualTo(1));

            gate.TrySetResult(true);
            Task.WhenAll(first, second).GetAwaiter().GetResult();

            Assert.That(handle.IsUnloaded, Is.True);
            handle.UnloadAsync().GetAwaiter().GetResult();
            Assert.That(unloadCalls, Is.EqualTo(1));

            var failOnce = true;
            var retryCalls = 0;
            var retryHandle = new UnitySceneHandle(default, () =>
            {
                retryCalls++;
                if (failOnce)
                {
                    failOnce = false;
                    throw new InvalidOperationException("unload failed");
                }

                return default;
            });

            Assert.Throws<InvalidOperationException>(() => retryHandle.UnloadAsync().AsTask().GetAwaiter().GetResult());
            Assert.That(retryHandle.IsUnloaded, Is.False);

            retryHandle.UnloadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(retryHandle.IsUnloaded, Is.True);
            Assert.That(retryCalls, Is.EqualTo(2));
        }

        [Test]
        public void UnitySceneLoader_GuardsNullNonUnityAndPreCanceled()
        {
            var loader = UnitySceneLoader.Shared;
            Assert.ThrowsAsync<ArgumentNullException>(async () => await loader.LoadAsync(null!, default));
            Assert.ThrowsAsync<ArgumentException>(async () =>
                await loader.LoadAsync(new NonUnitySceneSource(), default)
            );

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            Assert.CatchAsync<OperationCanceledException>(async () =>
                await loader.LoadHandleAsync(
                    UnitySceneSource.FromPath("Assets/Scenes/Missing.unity"),
                    cancellationToken: cts.Token
                )
            );
        }

        [Test]
        public void GameObjectScreenPresentation_AllowsNullBlockerAndDestroyedRoot()
        {
            var root = new GameObject("ScreenRootNoBlocker");
            var presentation = new GameObjectScreenPresentation(root);

            Assert.DoesNotThrow(() => presentation.SetInputBlocked(true));
            Assert.DoesNotThrow(() => presentation.SetInputBlocked(false));

            UnityEngine.Object.DestroyImmediate(root);

            Assert.DoesNotThrow(() => presentation.ShowAsync().GetAwaiter().GetResult());
            Assert.DoesNotThrow(() => presentation.HideAsync().GetAwaiter().GetResult());
        }

        [Test]
        public void UnitySceneHandle_GuardsNullUnloadAsync()
        {
            Assert.Throws<ArgumentNullException>(() => new UnitySceneHandle(default, null!));
        }

        [Test]
        public void UnitySceneHandle_SynchronousUnloadAndSynchronousReentrantUnload()
        {
            var syncCalls = 0;
            var syncHandle = new UnitySceneHandle(default, () =>
            {
                syncCalls++;
                return default;
            });

            syncHandle.UnloadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(syncHandle.IsUnloaded, Is.True);
            Assert.That(syncCalls, Is.EqualTo(1));

            syncHandle.UnloadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(syncCalls, Is.EqualTo(1));

            UnitySceneHandle? reentrantHandle = null;
            ValueTask reentrantTask = default;
            var reentrantCalls = 0;
            reentrantHandle = new UnitySceneHandle(default, () =>
            {
                reentrantCalls++;
                reentrantTask = reentrantHandle!.UnloadAsync();
                return default;
            });

            var outerTask = reentrantHandle.UnloadAsync().AsTask();
            Assert.That(outerTask.Wait(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(reentrantTask.AsTask().Wait(TimeSpan.FromSeconds(5)), Is.True);
            Assert.That(reentrantHandle.IsUnloaded, Is.True);
            Assert.That(reentrantCalls, Is.EqualTo(1));
        }

        [Test]
        public void UnitySceneHandle_ConcurrentAsyncFailurePropagatesToAllWaiters_AndRetriesSuccessfully()
        {
            var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;
            var handle = new UnitySceneHandle(default, async () =>
            {
                calls++;
                if (calls == 1)
                {
                    await gate.Task.ConfigureAwait(false);
                    throw new InvalidOperationException("async unload failed");
                }
            });

            var first = handle.UnloadAsync().AsTask();
            var second = handle.UnloadAsync().AsTask();

            Assert.That(first.IsCompleted, Is.False);
            Assert.That(second.IsCompleted, Is.False);
            Assert.That(calls, Is.EqualTo(1));

            gate.TrySetResult(true);

            Assert.Throws<InvalidOperationException>(() => first.GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => second.GetAwaiter().GetResult());
            Assert.That(handle.IsUnloaded, Is.False);

            handle.UnloadAsync().AsTask().GetAwaiter().GetResult();
            Assert.That(handle.IsUnloaded, Is.True);
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void UnitySceneHandle_WithContentResolver_ResolvesLazilyAndCachesOnce()
        {
            var cleanups = new IAsyncDisposable[] { new DummyAsyncDisposable() };
            var content = new FakeUnitySceneContent(asyncCleanups: cleanups);
            var resolveCount = 0;

            var baseHandle = new UnitySceneHandle(default, () => default);
            var resolvedHandle = baseHandle.WithContentResolver(_ =>
            {
                resolveCount++;
                return content;
            });

            Assert.That(resolveCount, Is.EqualTo(0));
            Assert.That(resolvedHandle.Handler, Is.Null);
            Assert.That(resolvedHandle.ScreenNavigator, Is.Null);
            Assert.That(resolvedHandle.AsyncCleanups, Is.SameAs(cleanups));
            Assert.That(resolveCount, Is.EqualTo(1));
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
        public IEnumerator UnitySceneLoader_AwaitWithCancellationSafety_HandlesSuccessFailureAndLateCancelUnload() =>
            RunAsync(async () =>
            {
                using (var successCts = new CancellationTokenSource())
                {
                    var finishedCalls = 0;
                    var expected = new UnitySceneHandle(default, () => default);
                    var result = await UnitySceneLoader.AwaitWithCancellationSafetyAsync(
                        new ValueTask<UnitySceneHandle>(expected),
                        () => finishedCalls++,
                        successCts.Token
                    );

                    Assert.That(result, Is.SameAs(expected));
                    Assert.That(finishedCalls, Is.EqualTo(1));
                    Assert.That(expected.IsUnloaded, Is.False);
                }

                using (var failureCts = new CancellationTokenSource())
                {
                    var finishedCalls = 0;
                    var failedTask = new ValueTask<UnitySceneHandle>(
                        Task.FromException<UnitySceneHandle>(new InvalidOperationException("load failed"))
                    );

                    await AssertThrowsAsync<InvalidOperationException>(async () =>
                        await UnitySceneLoader.AwaitWithCancellationSafetyAsync(
                            failedTask,
                            () => finishedCalls++,
                            failureCts.Token
                        )
                    );
                    Assert.That(finishedCalls, Is.EqualTo(1));
                }

                using (var cancelCts = new CancellationTokenSource())
                {
                    var loadTcs = new TaskCompletionSource<UnitySceneHandle>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var unloadCompleted = new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var finishedCalls = 0;
                    var lateHandle = new UnitySceneHandle(default, () =>
                    {
                        unloadCompleted.TrySetResult(true);
                        return default;
                    });

                    var awaitTask = UnitySceneLoader
                        .AwaitWithCancellationSafetyAsync(
                            new ValueTask<UnitySceneHandle>(loadTcs.Task),
                            () => finishedCalls++,
                            cancelCts.Token
                        )
                        .AsTask();

                    cancelCts.Cancel();
                    await AssertThrowsAsync<OperationCanceledException>(async () => await awaitTask);

                    loadTcs.TrySetResult(lateHandle);
                    var completed = await Task.WhenAny(unloadCompleted.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                    Assert.That(completed, Is.SameAs(unloadCompleted.Task));
                    Assert.That(lateHandle.IsUnloaded, Is.True);
                    Assert.That(finishedCalls, Is.EqualTo(1));
                }
            });

        [UnityTest]
        public IEnumerator UnitySceneLoader_AwaitWithCancellationSafety_OnFinishedExceptionDoesNotHangAndUnloads() =>
            RunAsync(async () =>
            {
                using (var cts = new CancellationTokenSource())
                {
                    var loadTcs = new TaskCompletionSource<UnitySceneHandle>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var unloadCalls = 0;
                    var handle = new UnitySceneHandle(default, () =>
                    {
                        unloadCalls++;
                        return default;
                    });

                    var awaitTask = UnitySceneLoader
                        .AwaitWithCancellationSafetyAsync(
                            new ValueTask<UnitySceneHandle>(loadTcs.Task),
                            () => throw new InvalidOperationException("onFinished failed"),
                            cts.Token
                        )
                        .AsTask();

                    loadTcs.TrySetResult(handle);

                    var completed = await Task.WhenAny(awaitTask, Task.Delay(TimeSpan.FromSeconds(5)));
                    Assert.That(completed, Is.SameAs(awaitTask));
                    await AssertThrowsAsync<InvalidOperationException>(async () => await awaitTask);
                    Assert.That(unloadCalls, Is.EqualTo(1));
                    Assert.That(handle.IsUnloaded, Is.True);
                }

                using (var cancelCts = new CancellationTokenSource())
                {
                    var loadTcs = new TaskCompletionSource<UnitySceneHandle>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var unloadCompleted = new TaskCompletionSource<bool>(
                        TaskCreationOptions.RunContinuationsAsynchronously
                    );
                    var handle = new UnitySceneHandle(default, () =>
                    {
                        unloadCompleted.TrySetResult(true);
                        return default;
                    });

                    var awaitTask = UnitySceneLoader
                        .AwaitWithCancellationSafetyAsync(
                            new ValueTask<UnitySceneHandle>(loadTcs.Task),
                            () => throw new InvalidOperationException("onFinished failed after cancel"),
                            cancelCts.Token
                        )
                        .AsTask();

                    cancelCts.Cancel();
                    await AssertThrowsAsync<OperationCanceledException>(async () => await awaitTask);

                    loadTcs.TrySetResult(handle);
                    var completed = await Task.WhenAny(unloadCompleted.Task, Task.Delay(TimeSpan.FromSeconds(5)));
                    Assert.That(completed, Is.SameAs(unloadCompleted.Task));
                    Assert.That(handle.IsUnloaded, Is.True);
                }
            });
    }
}
