using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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

namespace UnityKits.AssetLoading.Pooling.Tests.EditMode
{
    public sealed class AssetPoolEditModeTests
    {
        private const int MaxWaitFrames = 300;
        private FakeComponentAssetBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new FakeComponentAssetBackend { ComponentToAttach = typeof(PoolProbe) };
            _loader = new AssetLoader(_backend);
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        [Test]
        public void CreateAsync_NullArguments_ThrowSynchronously()
        {
            Assert.Throws<ArgumentNullException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(null!, "address", prefab => new RecordingProbePolicy(
                    prefab,
                    _backend.Events
                ))
            );
            Assert.Throws<ArgumentNullException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(_loader, null!, prefab => new RecordingProbePolicy(
                    prefab,
                    _backend.Events
                ))
            );
            Assert.Throws<ArgumentNullException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(
                    _loader,
                    "address",
                    (Func<PoolProbe, IPooledObjectPolicy<PoolProbe>>)null!
                )
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(
                    _loader,
                    "address",
                    prefab => new RecordingProbePolicy(prefab, _backend.Events),
                    prewarmCount: -1
                )
            );
        }

        [Test]
        public void CreateAsync_NegativeMaxCapacity_ThrowsSynchronouslyWithoutLoading()
        {
            var factoryCalls = 0;

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(
                    _loader,
                    "probe",
                    prefab =>
                    {
                        factoryCalls++;
                        return new RecordingProbePolicy(prefab, _backend.Events);
                    },
                    maxCapacity: -1
                )
            );
            Assert.That(factoryCalls, Is.EqualTo(0));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void CreateAsync_EmptyOrWhitespaceAddress_ThrowsSynchronously()
        {
            Assert.Throws<ArgumentException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(_loader, "", prefab => new RecordingProbePolicy(
                    prefab,
                    _backend.Events
                ))
            );
            Assert.Throws<ArgumentException>(() =>
                _ = AssetPool<PoolProbe>.CreateAsync(_loader, " ", prefab => new RecordingProbePolicy(
                    prefab,
                    _backend.Events
                ))
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Builder_WithInactiveRootName_NullOrWhitespaceThrows()
        {
            Assert.Throws<ArgumentNullException>(() =>
                _ = AssetPool.Create<PoolProbe>(_loader, "probe").WithInactiveRootName(null!)
            );
            Assert.Throws<ArgumentException>(() =>
                _ = AssetPool.Create<PoolProbe>(_loader, "probe").WithInactiveRootName("")
            );
            Assert.Throws<ArgumentException>(() =>
                _ = AssetPool.Create<PoolProbe>(_loader, "probe").WithInactiveRootName("   ")
            );
        }

        [Test]
        public void Builder_WithPolicyFactoryCombinedWithPrefabOptions_ThrowsInvalidOperationExceptionWithoutLoading()
        {
            Assert.Throws<InvalidOperationException>(() =>
                _ = AssetPool
                    .Create<PoolProbe>(_loader, "probe")
                    .WithActiveParent(null)
                    .WithPolicyFactory(prefab => new RecordingProbePolicy(prefab, _backend.Events))
                    .BuildAsync()
            );
            Assert.Throws<InvalidOperationException>(() =>
                _ = AssetPool
                    .Create<PoolProbe>(_loader, "probe")
                    .WithInactiveParent(null)
                    .WithPolicyFactory(prefab => new RecordingProbePolicy(prefab, _backend.Events))
                    .BuildAsync()
            );
            Assert.Throws<InvalidOperationException>(() =>
                _ = AssetPool
                    .Create<PoolProbe>(_loader, "probe")
                    .WithInactiveRootName("CustomRoot")
                    .WithPolicyFactory(prefab => new RecordingProbePolicy(prefab, _backend.Events))
                    .BuildAsync()
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void FluentBuilder_CreatesConfiguredAssetPoolAndExposesStats()
        {
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithMaxCapacity(4)
                .WithMaxActive(1)
                .WithPrewarm(3)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            using (pool)
            {
                Assert.That(pool.CountInactive, Is.EqualTo(3));
                Assert.That(pool.MaxCapacity, Is.EqualTo(4));
                Assert.That(pool.MaxActive, Is.EqualTo(1));
                Assert.That(pool.TotalCreated, Is.EqualTo(3));
                Assert.That(pool.TotalRented, Is.EqualTo(0));
                Assert.That(pool.TotalDestroyed, Is.EqualTo(0));
                Assert.That(pool.PeakActive, Is.EqualTo(0));
                Assert.That(pool.Pool, Is.Not.Null);

                Assert.That(pool.TryRent(out var first), Is.True);
                Assert.That(pool.TryRent(out var second), Is.False);
                Assert.That(second.IsValid, Is.False);
                Assert.That(pool.PeakActive, Is.EqualTo(1));
                Assert.That(pool.TotalRented, Is.EqualTo(1));

                first.Return();
                pool.TrimExcess(1);
                Assert.That(pool.CountInactive, Is.EqualTo(1));
                Assert.That(pool.TotalDestroyed, Is.EqualTo(2));
            }

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void IsDisposed_ReflectsInnerPoolDisposalAndStillReleasesLeaseOnOuterDispose()
        {
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPrewarm(1)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            Assert.That(pool.IsDisposed, Is.False);

            pool.Pool.Dispose();
            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            pool.Dispose();
            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void CreateAsync_RentReturnsInstanceCreatedFromLoadedPrefab()
        {
            var pool = AssetPool<PoolProbe>
                .CreateAsync(_loader, "probe", prefab => new RecordingProbePolicy(prefab, _backend.Events))
                .GetAwaiter()
                .GetResult();
            using (pool)
            {
                using var handle = pool.Rent();

                Assert.That(handle.Value, Is.Not.Null);
                Assert.That(pool.CountActive, Is.EqualTo(1));
                Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            }

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void CreateAsync_PrewarmCreatesInstances()
        {
            var pool = AssetPool<PoolProbe>
                .CreateAsync(
                    _loader,
                    "probe",
                    prefab => new RecordingProbePolicy(prefab, _backend.Events),
                    prewarmCount: 2
                )
                .GetAwaiter()
                .GetResult();
            using (pool)
            {
                Assert.That(pool.CountInactive, Is.EqualTo(2));
            }
        }

        [Test]
        public void CreateAsync_SimpleForm_UsesDefaultPrefabPolicy()
        {
            var pool = AssetPool<PoolProbe>.CreateAsync(_loader, "probe").GetAwaiter().GetResult();
            using (pool)
            {
                var handle = pool.Rent();
                var instance = handle.Value;

                Assert.That(instance.transform.parent, Is.Null);
                Assert.That(instance.gameObject.activeSelf, Is.True);

                handle.Dispose();

                Assert.That(instance.transform.parent, Is.Not.Null);
                Assert.That(instance.transform.parent.gameObject.activeSelf, Is.False);
            }

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void CreateAsync_ComponentMissing_ReleasesLeaseAndThrows()
        {
            _backend.ComponentToAttach = null;

            var task = AssetPool<PoolProbe>.CreateAsync(_loader, "probe", prefab => new RecordingProbePolicy(
                prefab,
                _backend.Events
            ));

            Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CreateAsync_PolicyFactoryReturnsNull_ReleasesLeaseAndThrows()
        {
            var task = AssetPool<PoolProbe>.CreateAsync(_loader, "probe", _ => null!);

            Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CreateAsync_PolicyFactoryThrows_ReleasesLeaseAndRethrows()
        {
            var task = AssetPool<PoolProbe>.CreateAsync(_loader, "probe", _ =>
                throw new InvalidOperationException("factory failed")
            );

            Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CreateAsync_PrewarmThrows_ReleasesLeaseAndRethrows()
        {
            var task = AssetPool<PoolProbe>.CreateAsync(
                _loader,
                "probe",
                prefab => new RecordingProbePolicy(prefab, _backend.Events, throwOnCreate: true),
                prewarmCount: 1
            );

            Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CreateAsync_CanceledToken_ThrowsOperationCanceledException()
        {
            using var source = new CancellationTokenSource();
            source.Cancel();

            var task = AssetPool<PoolProbe>.CreateAsync(
                _loader,
                "probe",
                prefab => new RecordingProbePolicy(prefab, _backend.Events),
                cancellationToken: source.Token
            );

            Assert.Catch<OperationCanceledException>(() => task.GetAwaiter().GetResult());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_DestroysPooledInstancesBeforeReleasingLease()
        {
            var pool = AssetPool<PoolProbe>
                .CreateAsync(_loader, "probe", prefab => new RecordingProbePolicy(prefab, _backend.Events))
                .GetAwaiter()
                .GetResult();

            var handle = pool.Rent();
            handle.Dispose();
            pool.Dispose();

            Assert.That(_backend.Events, Is.EqualTo(new[] { "OnDestroy", "Release" }));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_OnDestroyThrows_StillReleasesLease()
        {
            var pool = AssetPool<PoolProbe>
                .CreateAsync(
                    _loader,
                    "probe",
                    prefab => new RecordingProbePolicy(prefab, _backend.Events, throwOnDestroy: true),
                    prewarmCount: 1
                )
                .GetAwaiter()
                .GetResult();

            Assert.Throws<InvalidOperationException>(() => pool.Dispose());
            Assert.That(_backend.Events, Is.EqualTo(new[] { "OnDestroy", "Release" }));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Builder_WithMaxActiveZeroOrNegative_ThrowsArgumentOutOfRangeExceptionWithoutLoading()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _ = AssetPool.Create<PoolProbe>(_loader, "probe").WithMaxActive(0)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                _ = AssetPool.Create<PoolProbe>(_loader, "probe").WithMaxActive(-1)
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_CalledTwice_IsIdempotent()
        {
            var logger = new RecordingLogger();
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPrewarm(1)
                .WithLogger(logger)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            pool.Dispose();
            pool.Dispose();

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(logger.Warnings, Is.Empty);
        }

        [Test]
        public void Dispose_WithOutstandingRentals_LogsWarningAndDefersLeaseReleaseUntilAllReturned()
        {
            var logger = new RecordingLogger();
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPolicyFactory(prefab => new RecordingProbePolicy(prefab, _backend.Events))
                .WithLogger(logger)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            var first = pool.Rent();
            var second = pool.Rent();

            pool.Dispose();
            pool.Dispose();

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(
                logger.Warnings,
                Is.EqualTo(
                    new[]
                    {
                        "AssetPool<PoolProbe> was disposed with 2 instance(s) still rented out. They are destroyed when returned.",
                    }
                )
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(0));

            first.Dispose();

            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(0));

            second.Dispose();

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(_backend.Events, Is.EqualTo(new[] { "OnDestroy", "OnDestroy", "Release" }));
        }

        [Test]
        public void RentCallbacksAndPoolOperations_ForwardToUnderlyingPool()
        {
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithMaxCapacity(4)
                .WithMaxActive(2)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            using (pool)
            {
                pool.Prewarm(3);
                Assert.That(pool.CountInactive, Is.EqualTo(3));
                Assert.That(pool.CountAll, Is.EqualTo(3));

                var activeDuringAction = 0;
                pool.Rent(instance =>
                {
                    Assert.That(instance != null, Is.True);
                    activeDuringAction = pool.CountActive;
                });
                Assert.That(activeDuringAction, Is.EqualTo(1));
                Assert.That(pool.CountActive, Is.EqualTo(0));

                var rentedName = pool.Rent(instance =>
                {
                    Assert.That(pool.CountActive, Is.EqualTo(1));
                    return instance.name;
                });
                Assert.That(rentedName, Is.Not.Null.And.Not.Empty);
                Assert.That(pool.CountActive, Is.EqualTo(0));

                var stats = pool.GetStats();
                Assert.That(stats.CountActive, Is.EqualTo(pool.CountActive));
                Assert.That(stats.CountInactive, Is.EqualTo(pool.CountInactive));
                Assert.That(stats.MaxCapacity, Is.EqualTo(4));
                Assert.That(stats.MaxActive, Is.EqualTo(2));
                Assert.That(stats.PeakActive, Is.EqualTo(1));
                Assert.That(stats.TotalRented, Is.EqualTo(2));
                Assert.That(stats.TotalCreated, Is.EqualTo(3));
                Assert.That(stats.TotalDestroyed, Is.EqualTo(0));

                pool.TrimExcess(1);
                Assert.That(pool.CountInactive, Is.EqualTo(1));
                Assert.That(pool.TotalDestroyed, Is.EqualTo(2));

                pool.Clear();
                Assert.That(pool.CountInactive, Is.EqualTo(0));
                Assert.That(pool.TotalDestroyed, Is.EqualTo(3));
            }
        }

        [Test]
        public void Events_StatsChangedRentedReturned_ForwardSubscribeAndUnsubscribe()
        {
            var pool = AssetPool.Create<PoolProbe>(_loader, "probe").BuildAsync().GetAwaiter().GetResult();

            using (pool)
            {
                var statsEvents = new List<PoolStats>();
                var rentedItems = new List<PoolProbe>();
                var returnedItems = new List<PoolProbe>();

                void OnStatsChanged(PoolStats stats) => statsEvents.Add(stats);
                void OnRented(PoolProbe item) => rentedItems.Add(item);
                void OnReturned(PoolProbe item) => returnedItems.Add(item);

                pool.StatsChanged += OnStatsChanged;
                pool.Rented += OnRented;
                pool.Returned += OnReturned;

                using (var first = pool.Rent())
                {
                    Assert.That(rentedItems, Is.EqualTo(new[] { first.Value }));
                    Assert.That(statsEvents.Count, Is.EqualTo(1));
                    Assert.That(statsEvents[0].CountActive, Is.EqualTo(1));
                }

                Assert.That(returnedItems.Count, Is.EqualTo(1));
                Assert.That(returnedItems[0], Is.SameAs(rentedItems[0]));
                Assert.That(statsEvents.Count, Is.EqualTo(2));
                Assert.That(statsEvents[1].CountActive, Is.EqualTo(0));

                pool.StatsChanged -= OnStatsChanged;
                pool.Rented -= OnRented;
                pool.Returned -= OnReturned;

                using (pool.Rent()) { }

                Assert.That(rentedItems.Count, Is.EqualTo(1));
                Assert.That(returnedItems.Count, Is.EqualTo(1));
                Assert.That(statsEvents.Count, Is.EqualTo(2));
            }
        }

        [UnityTest]
        public IEnumerator Builder_MutatingPrefabParentsWhileLoadPending_UsesValuesCapturedAtBuildTime()
        {
            var deferredBackend = new DeferredEditModeBackend { ComponentToAttach = typeof(PoolProbe) };
            using var deferredLoader = new AssetLoader(deferredBackend);
            var firstActive = new GameObject("FirstActive");
            var secondActive = new GameObject("SecondActive");
            var firstInactive = new GameObject("FirstInactive");
            var secondInactive = new GameObject("SecondInactive");
            firstInactive.SetActive(false);
            secondInactive.SetActive(false);

            try
            {
                var builder = AssetPool
                    .Create<PoolProbe>(deferredLoader, "probe")
                    .WithActiveParent(firstActive.transform)
                    .WithInactiveParent(firstInactive.transform);

                var buildTask = builder.BuildAsync().AsTask();
                Assert.That(buildTask.IsCompleted, Is.False);

                builder.WithActiveParent(secondActive.transform).WithInactiveParent(secondInactive.transform);

                deferredBackend.CompleteNext();
                yield return WaitForTask(buildTask);

                using var pool = buildTask.GetAwaiter().GetResult();
                var handle = pool.Rent();
                var instance = handle.Value;

                Assert.That(instance.transform.parent, Is.EqualTo(firstActive.transform));

                handle.Dispose();

                Assert.That(instance.transform.parent, Is.EqualTo(firstInactive.transform));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(firstActive);
                UnityEngine.Object.DestroyImmediate(secondActive);
                UnityEngine.Object.DestroyImmediate(firstInactive);
                UnityEngine.Object.DestroyImmediate(secondInactive);
            }
        }

        [UnityTest]
        public IEnumerator Builder_MutatingInactiveRootNameWhileLoadPending_UsesValueCapturedAtBuildTime()
        {
            var deferredBackend = new DeferredEditModeBackend { ComponentToAttach = typeof(PoolProbe) };
            using var deferredLoader = new AssetLoader(deferredBackend);

            var builder = AssetPool.Create<PoolProbe>(deferredLoader, "probe").WithInactiveRootName("FirstRoot");

            var buildTask = builder.BuildAsync().AsTask();
            Assert.That(buildTask.IsCompleted, Is.False);

            builder.WithInactiveRootName("SecondRoot");

            deferredBackend.CompleteNext();
            yield return WaitForTask(buildTask);

            using var pool = buildTask.GetAwaiter().GetResult();
            var handle = pool.Rent();
            var instance = handle.Value;
            handle.Dispose();

            Assert.That(instance.transform.parent != null, Is.True);
            Assert.That(instance.transform.parent.name, Is.EqualTo("FirstRoot"));
        }

        [UnityTest]
        public IEnumerator CreateAsync_CanceledImmediatelyAfterLoadCompletes_ReleasesLeaseAndThrowsOperationCanceledException()
        {
            var deferredBackend = new DeferredEditModeBackend { ComponentToAttach = typeof(PoolProbe) };
            using var deferredLoader = new AssetLoader(deferredBackend);
            using var cts = new CancellationTokenSource();
            var cancelingLoader = new CancelingOnLoadAssetLoader(deferredLoader, cts);

            var buildTask = AssetPool.Create<PoolProbe>(cancelingLoader, "probe").BuildAsync(cts.Token).AsTask();

            Assert.That(buildTask.IsCompleted, Is.False);
            deferredBackend.CompleteNext();
            yield return WaitForTask(buildTask);

            Assert.Catch<OperationCanceledException>(() => buildTask.GetAwaiter().GetResult());
            Assert.That(deferredLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(deferredBackend.ReleaseCount, Is.EqualTo(1));
        }

        [Test]
        public void CreateAsync_PrewarmAndCleanupThrow_PreservesOriginalExceptionAndLogsCleanupErrors()
        {
            var logger = new RecordingLogger();
            _backend.ReleaseException = new NotSupportedException("release failed (injected)");

            var buildTask = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPolicyFactory(prefab => new RecordingProbePolicy(
                    prefab,
                    _backend.Events,
                    throwOnCreate: true,
                    throwOnDispose: true
                ))
                .WithPrewarm(1)
                .WithLogger(logger)
                .BuildAsync();

            var thrown = Assert.Throws<InvalidOperationException>(() => buildTask.GetAwaiter().GetResult());
            Assert.That(thrown!.Message, Is.EqualTo("create failed (injected)"));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(logger.Errors.Count, Is.EqualTo(2));
            Assert.That(logger.Errors[0].Exception, Is.TypeOf<NotSupportedException>());
            Assert.That(logger.Errors[1].Exception, Is.TypeOf<NotSupportedException>());
        }

        [UnityTest]
        public IEnumerator CreateAsync_CanceledAfterLoadAndLeaseDisposeThrows_PreservesOperationCanceledExceptionAndLogsError()
        {
            var logger = new RecordingLogger();
            var deferredBackend = new DeferredEditModeBackend
            {
                ComponentToAttach = typeof(PoolProbe),
                ReleaseException = new NotSupportedException("release failed (injected)"),
            };
            using var deferredLoader = new AssetLoader(deferredBackend);
            using var cts = new CancellationTokenSource();
            var cancelingLoader = new CancelingOnLoadAssetLoader(deferredLoader, cts);

            var buildTask = AssetPool
                .Create<PoolProbe>(cancelingLoader, "probe")
                .WithLogger(logger)
                .BuildAsync(cts.Token)
                .AsTask();

            Assert.That(buildTask.IsCompleted, Is.False);
            deferredBackend.CompleteNext();
            yield return WaitForTask(buildTask);

            Assert.Catch<OperationCanceledException>(() => buildTask.GetAwaiter().GetResult());
            Assert.That(deferredBackend.ReleaseCount, Is.EqualTo(1));
            Assert.That(deferredLoader.LoadedCount, Is.EqualTo(0));
            Assert.That(logger.Errors.Count, Is.EqualTo(1));
            Assert.That(logger.Errors[0].Exception, Is.TypeOf<NotSupportedException>());
        }

        [Test]
        public void Dispose_WhenUserStatsChangedThrowsOnLastReturn_StillReleasesLease()
        {
            _backend.ComponentToAttach = typeof(PoolProbe);
            var pool = AssetPool.Create<PoolProbe>(_loader, "probe").BuildAsync().GetAwaiter().GetResult();

            var rented = pool.Rent();
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            pool.Dispose();
            Assert.That(_loader.LoadedCount, Is.EqualTo(1));

            pool.StatsChanged += _ => throw new InvalidOperationException("listener boom");
            Assert.Throws<InvalidOperationException>(() => rented.Dispose());
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(_backend.ReleaseCount, Is.EqualTo(1));
        }

        private static IEnumerator WaitForTask(Task task)
        {
            var frames = 0;
            while (!task.IsCompleted)
            {
                if (++frames > MaxWaitFrames)
                {
                    Assert.Fail($"Task did not complete within {MaxWaitFrames} frames.");
                }

                yield return null;
            }
        }

        private sealed class FakeComponentAssetBackend : IAssetBackend
        {
            public List<string> Events { get; } = new();

            public int ReleaseCount { get; private set; }

            public Type? ComponentToAttach { get; set; }

            public Exception? ReleaseException { get; set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                cancellationToken.ThrowIfCancellationRequested();

                var asset = CreateAsset<T>(address);
                var released = false;
                return new ValueTask<LoadedAsset<T>>(new LoadedAsset<T>(asset, () =>
                    {
                        if (released)
                        {
                            return;
                        }

                        released = true;
                        ReleaseCount++;
                        Events.Add("Release");
                        if (asset is UnityEngine.Object unityObject && unityObject != null)
                        {
                            UnityEngine.Object.DestroyImmediate(unityObject);
                        }

                        if (ReleaseException is not null)
                        {
                            throw ReleaseException;
                        }
                    }));
            }

            private T CreateAsset<T>(string address)
                where T : class
            {
                if (typeof(T) == typeof(GameObject))
                {
                    var gameObject = new GameObject(address);
                    if (ComponentToAttach != null)
                    {
                        gameObject.AddComponent(ComponentToAttach);
                    }

                    return (T)(object)gameObject;
                }

                if (typeof(Component).IsAssignableFrom(typeof(T)))
                {
                    var gameObject = new GameObject(address);
                    return (T)(object)gameObject.AddComponent(typeof(T));
                }

                var scriptableObject = ScriptableObject.CreateInstance(typeof(T));
                scriptableObject.name = address;
                return (T)(object)scriptableObject;
            }
        }

        private sealed class DeferredEditModeBackend : IAssetBackend
        {
            private readonly Queue<Action> _pending = new();

            public int ReleaseCount { get; private set; }

            public Type? ComponentToAttach { get; set; }

            public Exception? ReleaseException { get; set; }

            public ValueTask<LoadedAsset<T>> LoadAsync<T>(string address, CancellationToken cancellationToken = default)
                where T : class
            {
                // Intentionally omit RunContinuationsAsynchronously so EditMode tests stay on the main thread.
                var tcs = new TaskCompletionSource<LoadedAsset<T>>();
                _pending.Enqueue(() =>
                {
                    var asset = CreateAsset<T>(address);
                    var released = false;
                    var loaded = new LoadedAsset<T>(asset, () =>
                    {
                        if (released)
                        {
                            return;
                        }

                        released = true;
                        ReleaseCount++;
                        if (asset is UnityEngine.Object unityObject && unityObject != null)
                        {
                            UnityEngine.Object.DestroyImmediate(unityObject);
                        }

                        if (ReleaseException is not null)
                        {
                            throw ReleaseException;
                        }
                    });
                    tcs.TrySetResult(loaded);
                });

                return new ValueTask<LoadedAsset<T>>(tcs.Task);
            }

            public void CompleteNext()
            {
                Assert.That(_pending.Count, Is.GreaterThan(0));
                _pending.Dequeue().Invoke();
            }

            private T CreateAsset<T>(string address)
                where T : class
            {
                if (typeof(T) == typeof(GameObject))
                {
                    var gameObject = new GameObject(address);
                    if (ComponentToAttach != null)
                    {
                        gameObject.AddComponent(ComponentToAttach);
                    }

                    return (T)(object)gameObject;
                }

                if (typeof(Component).IsAssignableFrom(typeof(T)))
                {
                    var gameObject = new GameObject(address);
                    return (T)(object)gameObject.AddComponent(typeof(T));
                }

                var scriptableObject = ScriptableObject.CreateInstance(typeof(T));
                scriptableObject.name = address;
                return (T)(object)scriptableObject;
            }
        }

        private sealed class CancelingOnLoadAssetLoader : IAssetLoader
        {
            private readonly IAssetLoader _inner;
            private readonly CancellationTokenSource _cts;

            public CancelingOnLoadAssetLoader(IAssetLoader inner, CancellationTokenSource cts)
            {
                _inner = inner;
                _cts = cts;
            }

            public int LoadedCount => _inner.LoadedCount;

            public int PendingCount => _inner.PendingCount;

            public bool IsDisposed => _inner.IsDisposed;

            public event Action<AssetLoaderStats>? StatsChanged
            {
                add => _inner.StatsChanged += value;
                remove => _inner.StatsChanged -= value;
            }

            public event Action<AssetLoadEvent>? AssetLoaded
            {
                add => _inner.AssetLoaded += value;
                remove => _inner.AssetLoaded -= value;
            }

            public event Action<AssetReleaseEvent>? AssetReleased
            {
                add => _inner.AssetReleased += value;
                remove => _inner.AssetReleased -= value;
            }

            public event Action<AssetLoadFailureEvent>? LoadFailed
            {
                add => _inner.LoadFailed += value;
                remove => _inner.LoadFailed -= value;
            }

            public AssetLoaderStats GetStats() => _inner.GetStats();

            public AssetLoaderSnapshot CaptureSnapshot(List<AssetEntrySnapshot> destination) =>
                _inner.CaptureSnapshot(destination);

            public IReadOnlyList<AssetEntrySnapshot> GetLoadedEntries() => _inner.GetLoadedEntries();

            public void CopyLoadedEntries(List<AssetEntrySnapshot> destination) =>
                _inner.CopyLoadedEntries(destination);

            public bool IsLoaded<T>(string address)
                where T : class => _inner.IsLoaded<T>(address);

            public bool IsPending<T>(string address)
                where T : class => _inner.IsPending<T>(address);

            public bool TryAcquireCached<T>(string address, [NotNullWhen(true)] out AssetLease<T>? lease)
                where T : class => _inner.TryAcquireCached(address, out lease);

            public async ValueTask<AssetLease<T>> LoadAsync<T>(
                string address,
                CancellationToken cancellationToken = default
            )
                where T : class
            {
                var lease = await _inner.LoadAsync<T>(address, CancellationToken.None);
                _cts.Cancel();
                return lease;
            }

            public ValueTask<AssetLeaseGroup<T>> LoadManyAsync<T>(
                IEnumerable<string> addresses,
                CancellationToken cancellationToken = default
            )
                where T : class => _inner.LoadManyAsync<T>(addresses, cancellationToken);

            public ValueTask UseAsync<T>(
                string address,
                Action<T> action,
                CancellationToken cancellationToken = default
            )
                where T : class => _inner.UseAsync(address, action, cancellationToken);

            public ValueTask<TResult> UseAsync<T, TResult>(
                string address,
                Func<T, TResult> func,
                CancellationToken cancellationToken = default
            )
                where T : class => _inner.UseAsync(address, func, cancellationToken);

            public void Dispose() => _inner.Dispose();
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Warnings { get; } = new();

            public List<(string Message, Exception? Exception)> Errors { get; } = new();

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
                else if (logLevel == LogLevel.Error)
                {
                    Errors.Add((formatter(state, exception), exception));
                }
            }
        }

        private sealed class RecordingProbePolicy : IPooledObjectPolicy<PoolProbe>, IDisposable
        {
            private readonly PoolProbe _prefab;
            private readonly List<string> _events;
            private readonly bool _throwOnCreate;
            private readonly bool _throwOnDestroy;
            private readonly bool _throwOnDispose;

            public RecordingProbePolicy(
                PoolProbe prefab,
                List<string> events,
                bool throwOnCreate = false,
                bool throwOnDestroy = false,
                bool throwOnDispose = false
            )
            {
                _prefab = prefab;
                _events = events;
                _throwOnCreate = throwOnCreate;
                _throwOnDestroy = throwOnDestroy;
                _throwOnDispose = throwOnDispose;
            }

            public PoolProbe Create()
            {
                if (_throwOnCreate)
                {
                    throw new InvalidOperationException("create failed (injected)");
                }

                return UnityEngine.Object.Instantiate(_prefab);
            }

            public void OnRent(PoolProbe item) { }

            public void OnReturn(PoolProbe item) { }

            public void OnDestroy(PoolProbe item)
            {
                _events.Add("OnDestroy");
                if (item != null)
                {
                    UnityEngine.Object.DestroyImmediate(item.gameObject);
                }

                if (_throwOnDestroy)
                {
                    throw new InvalidOperationException("destroy failed (injected)");
                }
            }

            public void Dispose()
            {
                if (_throwOnDispose)
                {
                    throw new NotSupportedException("policy dispose failed (injected)");
                }
            }
        }
    }
}
