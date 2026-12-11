using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.AssetLoading;
using UnityKits.AssetLoading.Pooling;
using UnityKits.Pooling;
using UnityKits.Pooling.Tests;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.AssetLoading.Pooling.Tests.PlayMode
{
    public sealed class AssetPoolPlayModeTests
    {
        private const int MaxWaitFrames = 300;
        private DeferredComponentAssetBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new DeferredComponentAssetBackend { ComponentToAttach = typeof(PoolProbe) };
            _loader = new AssetLoader(_backend);
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        private static IEnumerator WaitForTask(Task task)
        {
            var frames = 0;
            while (!task.IsCompleted)
            {
                Assert.That(frames, Is.LessThan(MaxWaitFrames), "Timed out waiting for async task.");
                frames++;
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator Dispose_WithOutstandingRental_LogsWarningAndDestroysInstanceOnReturn()
        {
            var created = new List<PoolProbe>();
            var logger = new RecordingLogger();
            var buildTask = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPolicyFactory(prefab => new TrackingPolicy(prefab, created))
                .WithLogger(logger)
                .BuildAsync()
                .AsTask();

            yield return null;
            _backend.CompleteNext("probe");
            yield return WaitForTask(buildTask);

            var pool = buildTask.Result;
            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(created, Is.EqualTo(new[] { instance }));

            pool.Dispose();

            Assert.That(
                logger.Warnings,
                Is.EqualTo(
                    new[]
                    {
                        "AssetPool<PoolProbe> was disposed with 1 instance(s) still rented out. They are destroyed when returned.",
                    }
                )
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(instance == null, Is.False);

            handle.Dispose();
            yield return null;

            Assert.That(instance == null, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator BuildAsync_CanceledDuringAsyncLoad_ThrowsAndDoesNotLeakLease()
        {
            using var cts = new CancellationTokenSource();
            var buildTask = AssetPool.Create<PoolProbe>(_loader, "probe-cancel").BuildAsync(cts.Token).AsTask();

            yield return null;
            Assert.That(buildTask.IsCompleted, Is.False);

            cts.Cancel();
            yield return WaitForTask(buildTask);

            Assert.That(
                buildTask.IsCanceled
                    || (buildTask.IsFaulted && buildTask.Exception?.InnerException is OperationCanceledException),
                Is.True
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator BuildAsync_WhenAsyncLoadFails_PropagatesExceptionWithoutLeak()
        {
            var buildTask = AssetPool.Create<PoolProbe>(_loader, "probe-fail").BuildAsync().AsTask();

            yield return null;
            Assert.That(buildTask.IsCompleted, Is.False);

            _backend.FailNext("probe-fail", new InvalidOperationException("async load failed"));
            yield return WaitForTask(buildTask);

            Assert.That(buildTask.IsFaulted, Is.True);
            Assert.That(buildTask.Exception?.GetBaseException(), Is.TypeOf<InvalidOperationException>());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator BuildAsync_ConcurrentSameAddress_LoadsOnceAndReleasesIndependently()
        {
            var firstTask = AssetPool.Create<PoolProbe>(_loader, "shared-probe").WithPrewarm(1).BuildAsync().AsTask();
            var secondTask = AssetPool.Create<PoolProbe>(_loader, "shared-probe").WithPrewarm(1).BuildAsync().AsTask();

            yield return null;
            Assert.That(_backend.PendingCount("shared-probe"), Is.EqualTo(1));

            _backend.CompleteNext("shared-probe");
            yield return WaitForTask(firstTask);
            yield return WaitForTask(secondTask);

            var firstPool = firstTask.Result;
            var secondPool = secondTask.Result;

            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(0));

            firstPool.Dispose();
            yield return null;

            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(0));

            using (var handle = secondPool.Rent())
            {
                Assert.That(handle.Value != null, Is.True);
            }

            secondPool.Dispose();
            yield return null;

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        private sealed class DeferredComponentAssetBackend : IAssetBackend
        {
            private readonly Dictionary<string, Queue<PendingLoad>> _pending = new(StringComparer.Ordinal);

            public int ReleaseCount { get; private set; }

            public Type? ComponentToAttach { get; set; }

            public int PendingCount(string address) => _pending.TryGetValue(address, out var queue) ? queue.Count : 0;

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();

                var tcs = new TaskCompletionSource<LoadedAsset<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
                CancellationTokenRegistration registration = default;
                registration = cancellationToken.Register(() =>
                {
                    try
                    {
                        tcs.TrySetCanceled(cancellationToken);
                    }
                    finally
                    {
                        registration.Dispose();
                    }
                });

                if (!_pending.TryGetValue(address, out var queue))
                {
                    queue = new Queue<PendingLoad>();
                    _pending[address] = queue;
                }

                queue.Enqueue(
                    new PendingLoad(
                        () =>
                        {
                            registration.Dispose();
                            if (tcs.Task.IsCompleted)
                            {
                                return;
                            }

                            var asset = CreateAsset<T>(address);
                            var released = false;
                            Action release = () =>
                            {
                                if (released)
                                {
                                    return;
                                }

                                released = true;
                                ReleaseCount++;
                                if (asset is Component component)
                                {
                                    if (component != null && component.gameObject != null)
                                    {
                                        UnityEngine.Object.Destroy(component.gameObject);
                                    }
                                }
                                else if (asset is UnityEngine.Object unityObject && unityObject != null)
                                {
                                    UnityEngine.Object.Destroy(unityObject);
                                }
                            };
                            var loaded = new LoadedAsset<T>(asset, release);
                            if (!tcs.TrySetResult(loaded))
                            {
                                release();
                            }
                        },
                        exception =>
                        {
                            registration.Dispose();
                            tcs.TrySetException(exception);
                        }
                    )
                );

                return new ValueTask<LoadedAsset<T>>(tcs.Task);
            }

            public void CompleteNext(string address)
            {
                Assert.That(_pending.TryGetValue(address, out var queue) && queue.Count > 0, Is.True);
                queue!.Dequeue().Complete();
            }

            public void FailNext(string address, Exception exception)
            {
                Assert.That(_pending.TryGetValue(address, out var queue) && queue.Count > 0, Is.True);
                queue!.Dequeue().Fail(exception);
            }

            private T CreateAsset<T>(string address)
                where T : class
            {
                if (typeof(T) == typeof(GameObject))
                {
                    var gameObject = new GameObject(address);
                    gameObject.SetActive(false);
                    if (ComponentToAttach != null)
                    {
                        gameObject.AddComponent(ComponentToAttach);
                    }

                    return (T)(object)gameObject;
                }

                if (typeof(Component).IsAssignableFrom(typeof(T)))
                {
                    var gameObject = new GameObject(address);
                    gameObject.SetActive(false);
                    return (T)(object)gameObject.AddComponent(typeof(T));
                }

                var scriptableObject = ScriptableObject.CreateInstance(typeof(T));
                scriptableObject.name = address;
                return (T)(object)scriptableObject;
            }

            private readonly struct PendingLoad
            {
                private readonly Action _complete;
                private readonly Action<Exception> _fail;

                public PendingLoad(Action complete, Action<Exception> fail)
                {
                    _complete = complete;
                    _fail = fail;
                }

                public void Complete() => _complete();

                public void Fail(Exception exception) => _fail(exception);
            }
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Warnings { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (logLevel == LogLevel.Warning)
                {
                    Warnings.Add(formatter(state, exception));
                }
            }
        }

        private sealed class TrackingPolicy : IPooledObjectPolicy<PoolProbe>
        {
            private readonly PoolProbe _prefab;
            private readonly List<PoolProbe> _created;

            public TrackingPolicy(PoolProbe prefab, List<PoolProbe> created)
            {
                _prefab = prefab;
                _created = created;
            }

            public PoolProbe Create()
            {
                var instance = UnityEngine.Object.Instantiate(_prefab);
                _created.Add(instance);
                return instance;
            }

            public void OnRent(PoolProbe item) { }

            public void OnReturn(PoolProbe item) { }

            public void OnDestroy(PoolProbe item)
            {
                if (item != null)
                {
                    UnityEngine.Object.Destroy(item.gameObject);
                }
            }
        }
    }
}
