using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Pooling.Tests;
using UnityKits.Pooling.VContainer;
using VContainer;

namespace UnityKits.Pooling.VContainer.Tests.EditMode
{
    public sealed class PoolingVContainerEditModeTests
    {
        private readonly List<GameObject> _cleanupObjects = new();
        private GameObject _prefabObject = null!;
        private PoolProbe _prefab = null!;

        [SetUp]
        public void SetUp()
        {
            _prefabObject = Track(new GameObject("VContainerProbePrefab"));
            _prefab = _prefabObject.AddComponent<PoolProbe>();
            _prefabObject.SetActive(false);
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = _cleanupObjects.Count - 1; i >= 0; i--)
            {
                var obj = _cleanupObjects[i];
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            _cleanupObjects.Clear();
        }

        private GameObject Track(GameObject obj)
        {
            _cleanupObjects.Add(obj);
            return obj;
        }

        [Test]
        public void VContainerPrefabPoolPolicy_NullResolver_ThrowsWithoutLeakingInactiveRoot()
        {
            const string customRootName = "LeakCheckVContainerPoolRoot";

            Assert.Throws<ArgumentNullException>(() =>
                _ = new VContainerPrefabPoolPolicy<PoolProbe>(null!, _prefab, inactiveRootName: customRootName)
            );
            Assert.That(GameObject.Find(customRootName), Is.Null);
            Assert.That(GameObject.Find($"Pool_{_prefab.name}"), Is.Null);
        }

        [Test]
        public void VContainerPrefabPoolPolicy_NullPrefab_ThrowsArgumentNullException()
        {
            var builder = new ContainerBuilder();
            using var container = builder.Build();

            Assert.Throws<ArgumentNullException>(() => _ = new VContainerPrefabPoolPolicy<PoolProbe>(container, null!));
        }

        [Test]
        public void RegisterObjectPool_InvalidArguments_Throw()
        {
            var builder = new ContainerBuilder();
            var policy = new RecordingPolicy();

            Assert.Throws<ArgumentNullException>(() =>
                _ = PoolingVContainerExtensions.RegisterObjectPool<TestItem>(null!, policy)
            );
            Assert.Throws<ArgumentNullException>(() =>
                _ = builder.RegisterObjectPool((IPooledObjectPolicy<TestItem>)null!)
            );
            Assert.Throws<ArgumentNullException>(() =>
                _ = PoolingVContainerExtensions.RegisterObjectPool<TestItem>(
                    null!,
                    (Func<IObjectResolver, IPooledObjectPolicy<TestItem>>)(_ => policy)
                )
            );
            Assert.Throws<ArgumentNullException>(() =>
                _ = builder.RegisterObjectPool((Func<IObjectResolver, IPooledObjectPolicy<TestItem>>)null!)
            );

            Assert.Throws<ArgumentException>(() => _ = builder.RegisterObjectPool(policy, Lifetime.Scoped));
            Assert.Throws<ArgumentException>(() => _ = builder.RegisterObjectPool(policy, Lifetime.Transient));

            var reg = builder.RegisterObjectPool(_ => new RecordingPolicy());
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithMaxCapacity(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithMaxActive(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithPrewarm(-1));
            Assert.Throws<ArgumentNullException>(() => _ = reg.Configure(null!));
        }

        [Test]
        public void RegisterObjectPool_WithPolicyInstance_AppliesOptionsAndDisposesWithContainer()
        {
            var policy = new RecordingPolicy();
            var configured = false;

            var builder = new ContainerBuilder();
            builder
                .RegisterObjectPool(policy)
                .WithMaxCapacity(6)
                .WithMaxActive(2)
                .WithPrewarm(3)
                .Configure(p =>
                {
                    configured = true;
                    Assert.That(p.CountInactive, Is.EqualTo(3));
                });

            ObjectPool<TestItem> pool;
            using (var container = builder.Build())
            {
                pool = container.Resolve<ObjectPool<TestItem>>();
                Assert.That(configured, Is.True);
                Assert.That(pool.MaxCapacity, Is.EqualTo(6));
                Assert.That(pool.MaxActive, Is.EqualTo(2));
                Assert.That(pool.CountInactive, Is.EqualTo(3));
                Assert.That(pool.IsDisposed, Is.False);
                Assert.That(policy.Disposed, Is.False);
            }

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(policy.Disposed, Is.True);
            Assert.That(policy.DestroyedCount, Is.EqualTo(3));
        }

        [Test]
        public void RegisterObjectPool_WithPolicyFactory_SupportsScopedLifetime()
        {
            var createdPolicies = new List<RecordingPolicy>();
            var builder = new ContainerBuilder();
            builder
                .RegisterObjectPool(
                    _ =>
                    {
                        var p = new RecordingPolicy();
                        createdPolicies.Add(p);
                        return p;
                    },
                    Lifetime.Scoped
                )
                .WithPrewarm(1);

            using var root = builder.Build();
            ObjectPool<TestItem> scopedPool;
            using (var scope = root.CreateScope())
            {
                scopedPool = scope.Resolve<ObjectPool<TestItem>>();
                Assert.That(scopedPool.CountInactive, Is.EqualTo(1));
                Assert.That(createdPolicies.Count, Is.EqualTo(1));
            }

            Assert.That(scopedPool.IsDisposed, Is.True);
            Assert.That(createdPolicies[0].Disposed, Is.True);
        }

        [Test]
        public void RegisterObjectPool_WhenPrewarmThrows_DisposesPoolAndPolicy()
        {
            var policy = new RecordingPolicy { ThrowAfterCreates = 1 };
            var builder = new ContainerBuilder();
            builder.RegisterObjectPool(policy).WithPrewarm(3);

            using var container = builder.Build();
            Assert.Throws<InvalidOperationException>(() => _ = container.Resolve<ObjectPool<TestItem>>());
            Assert.That(policy.Disposed, Is.True);
            Assert.That(policy.DestroyedCount, Is.EqualTo(1));
        }

        [Test]
        public void RegisterObjectPool_WhenConfigureThrows_DisposesPoolAndPolicy()
        {
            var policy = new RecordingPolicy();
            var builder = new ContainerBuilder();
            builder
                .RegisterObjectPool(policy)
                .WithPrewarm(2)
                .Configure(_ => throw new InvalidOperationException("configure failed"));

            using var container = builder.Build();
            Assert.Throws<InvalidOperationException>(() => _ = container.Resolve<ObjectPool<TestItem>>());
            Assert.That(policy.Disposed, Is.True);
            Assert.That(policy.DestroyedCount, Is.EqualTo(2));
        }

        [Test]
        public void RegisterPrefabPool_InvalidArguments_Throw()
        {
            var builder = new ContainerBuilder();

            Assert.Throws<ArgumentNullException>(() =>
                _ = PoolingVContainerExtensions.RegisterPrefabPool(null!, _prefab)
            );
            Assert.Throws<ArgumentNullException>(() => _ = builder.RegisterPrefabPool<PoolProbe>(null!));

            var reg = builder.RegisterPrefabPool(_prefab);
            Assert.Throws<ArgumentNullException>(() => _ = reg.WithInactiveRootName(null!));
            Assert.Throws<ArgumentException>(() => _ = reg.WithInactiveRootName(""));
            Assert.Throws<ArgumentException>(() => _ = reg.WithInactiveRootName("   "));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithMaxCapacity(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithMaxActive(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = reg.WithPrewarm(-1));
            Assert.Throws<ArgumentNullException>(() => _ = reg.Configure(null!));
        }

        [Test]
        public void RegisterPrefabPool_WithAllOptions_AppliesConfigurationAndDisposesWithContainer()
        {
            var activeParent = Track(new GameObject("VContainerActiveParent"));
            var inactiveParent = Track(new GameObject("VContainerInactiveParent"));
            inactiveParent.SetActive(false);

            var configuredCount = 0;
            var builder = new ContainerBuilder();
            builder
                .RegisterPrefabPool(_prefab)
                .WithActiveParent(activeParent.transform)
                .WithInactiveParent(inactiveParent.transform)
                .WithResetAnimators(false)
                .WithMaxCapacity(5)
                .WithMaxActive(2)
                .WithPrewarm(2)
                .Configure(p => configuredCount = p.CountInactive);

            ObjectPool<PoolProbe> pool;
            using (var container = builder.Build())
            {
                pool = container.Resolve<ObjectPool<PoolProbe>>();
                Assert.That(configuredCount, Is.EqualTo(2));
                Assert.That(pool.MaxCapacity, Is.EqualTo(5));
                Assert.That(pool.MaxActive, Is.EqualTo(2));
                Assert.That(pool.CountInactive, Is.EqualTo(2));
                Assert.That(inactiveParent.transform.childCount, Is.EqualTo(2));

                using var handle = pool.Rent();
                Assert.That(handle.Value.transform.parent, Is.SameAs(activeParent.transform));
                Assert.That(handle.Value.gameObject.activeSelf, Is.True);
            }

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That((bool)inactiveParent, Is.True);
            Assert.That(inactiveParent!.transform.childCount, Is.EqualTo(0));
        }

        [Test]
        public void RegisterPrefabPool_WhenConfigureThrows_DisposesAutoCreatedInactiveRoot()
        {
            const string rootName = "VContainerConfigureThrowRoot";
            var builder = new ContainerBuilder();
            builder
                .RegisterPrefabPool(_prefab)
                .WithInactiveRootName(rootName)
                .WithPrewarm(1)
                .Configure(_ => throw new InvalidOperationException("prefab configure failed"));

            using var container = builder.Build();
            Assert.Throws<InvalidOperationException>(() => _ = container.Resolve<ObjectPool<PoolProbe>>());
            Assert.That(GameObject.Find(rootName), Is.Null);
        }

        private sealed class TestItem { }

        private sealed class RecordingPolicy : IPooledObjectPolicy<TestItem>, IDisposable
        {
            private int _created;

            public int ThrowAfterCreates { get; set; } = int.MaxValue;

            public int DestroyedCount { get; private set; }

            public bool Disposed { get; private set; }

            public TestItem Create()
            {
                if (_created >= ThrowAfterCreates)
                {
                    throw new InvalidOperationException("create failed");
                }

                _created++;
                return new TestItem();
            }

            public void OnRent(TestItem item) { }

            public void OnReturn(TestItem item) { }

            public void OnDestroy(TestItem item)
            {
                DestroyedCount++;
            }

            public void Dispose()
            {
                Disposed = true;
            }
        }
    }
}
