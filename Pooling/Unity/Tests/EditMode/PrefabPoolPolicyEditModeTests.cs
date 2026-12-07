using System;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Pooling.Tests
{
    public sealed class PrefabPoolPolicyEditModeTests
    {
        private GameObject _prefabObject = null!;
        private PoolProbe _prefab = null!;

        [SetUp]
        public void SetUp()
        {
            _prefabObject = new GameObject("ProbePrefab");
            _prefab = _prefabObject.AddComponent<PoolProbe>();
            _prefabObject.SetActive(false);
        }

        [TearDown]
        public void TearDown()
        {
            if (_prefabObject != null)
            {
                UnityEngine.Object.DestroyImmediate(_prefabObject);
            }
        }

        [Test]
        public void Constructor_NullPrefab_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new PrefabPoolPolicy<PoolProbe>(null!));
        }

        [Test]
        public void Constructor_ActiveInactiveParent_ThrowsArgumentException()
        {
            var activeParent = new GameObject("ActiveParent");
            try
            {
                Assert.Throws<ArgumentException>(() =>
                    _ = new PrefabPoolPolicy<PoolProbe>(_prefab, inactiveParent: activeParent.transform)
                );
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(activeParent);
            }
        }

        [Test]
        public void FluentBuilder_CreatesConfiguredPoolWithCustomInactiveRootName()
        {
            var activeRoot = new GameObject("ActiveRoot");
            try
            {
                using var pool = ObjectPool
                    .Create(
                        new PrefabPoolPolicy<PoolProbe>(
                            _prefab,
                            activeParent: activeRoot.transform,
                            resetAnimators: false,
                            inactiveRootName: "CustomPoolRoot"
                        )
                    )
                    .WithMaxCapacity(8)
                    .WithPrewarm(2)
                    .Build();

                Assert.That(pool.CountInactive, Is.EqualTo(2));
                Assert.That(pool.MaxCapacity, Is.EqualTo(8));

                var handle = pool.Rent();
                var instance = handle.Value;
                Assert.That(instance.transform.parent, Is.SameAs(activeRoot.transform));
                Assert.That(instance.gameObject.activeSelf, Is.True);

                handle.Return();
                Assert.That(instance.transform.parent, Is.Not.Null);
                Assert.That(instance.transform.parent.name, Is.EqualTo("CustomPoolRoot"));
                Assert.That(instance.gameObject.activeSelf, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(activeRoot);
            }
        }

        [Test]
        public void Create_ReturnsInstanceUnderInactiveParent()
        {
            using var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);

            var instance = policy.Create();
            var root = instance.transform.parent;

            Assert.That(instance, Is.Not.SameAs(_prefab));
            Assert.That(root, Is.Not.Null);
            Assert.That(root.gameObject.activeSelf, Is.False);
            Assert.That(instance.gameObject.activeInHierarchy, Is.False);

            UnityEngine.Object.DestroyImmediate(instance.gameObject);
        }

        [Test]
        public void RentAndReturn_MoveInstanceBetweenParentsAndToggleActive()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(instance.transform.parent, Is.Null);
            Assert.That(instance.gameObject.activeSelf, Is.True);

            handle.Dispose();

            Assert.That(instance.transform.parent, Is.Not.Null);
            Assert.That(instance.gameObject.activeSelf, Is.False);
        }

        [Test]
        public void Return_AfterPoolDisposed_DoesNotThrowAndDestroysInstance()
        {
            var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            pool.Dispose();

            Assert.DoesNotThrow(() => handle.Dispose());
            Assert.That(instance == null, Is.True);
        }

        [Test]
        public void Return_AfterPolicyDisposed_DoesNotReparentToDestroyedInactiveParent()
        {
            var activeRoot = new GameObject("ActiveRoot");
            try
            {
                var policy = new PrefabPoolPolicy<PoolProbe>(_prefab, activeParent: activeRoot.transform);
                var pool = new ObjectPool<PoolProbe>(policy);

                var handle = pool.Rent();
                var instance = handle.Value;
                Assert.That(instance.transform.parent, Is.SameAs(activeRoot.transform));

                policy.Dispose();
                handle.Dispose();

                Assert.That(instance.transform.parent, Is.SameAs(activeRoot.transform));
                Assert.That(instance.gameObject.activeSelf, Is.False);

                UnityEngine.Object.DestroyImmediate(instance.gameObject);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(activeRoot);
            }
        }
    }
}
