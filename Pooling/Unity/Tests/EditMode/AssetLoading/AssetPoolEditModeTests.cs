using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.AssetLoading;
using UnityKits.Pooling.AssetLoading;
using UnityKits.Pooling.Tests;

namespace UnityKits.Pooling.AssetLoading.Tests.EditMode
{
    public sealed class AssetPoolEditModeTests
    {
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
                    .WithResetAnimators(false)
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

        private sealed class FakeComponentAssetBackend : IAssetBackend
        {
            public List<string> Events { get; } = new();

            public int ReleaseCount { get; private set; }

            public Type? ComponentToAttach { get; set; }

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

        private sealed class RecordingProbePolicy : IPooledObjectPolicy<PoolProbe>, IDisposable
        {
            private readonly PoolProbe _prefab;
            private readonly List<string> _events;
            private readonly bool _throwOnCreate;
            private readonly bool _throwOnDestroy;

            public RecordingProbePolicy(
                PoolProbe prefab,
                List<string> events,
                bool throwOnCreate = false,
                bool throwOnDestroy = false
            )
            {
                _prefab = prefab;
                _events = events;
                _throwOnCreate = throwOnCreate;
                _throwOnDestroy = throwOnDestroy;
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

            public void Dispose() { }
        }
    }
}
