using System;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Pooling.Unity;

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
                UnityEngine.Object.DestroyImmediate(_prefabObject);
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
                Assert.Throws<ArgumentException>(() => _ = new PrefabPoolPolicy<PoolProbe>(_prefab, inactiveParent: activeParent.transform));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(activeParent);
            }
        }

        [Test]
        public void Create_ReturnsInstanceUnderInactiveParent()
        {
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);

            var instance = policy.Create();
            var root = instance.transform.parent;

            Assert.That(instance, Is.Not.SameAs(_prefab));
            Assert.That(root, Is.Not.Null);
            Assert.That(root.gameObject.activeSelf, Is.False);
            Assert.That(instance.gameObject.activeInHierarchy, Is.False);

            UnityEngine.Object.DestroyImmediate(instance.gameObject);
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }

        [Test]
        public void RentAndReturn_MoveInstanceBetweenParentsAndToggleActive()
        {
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);
            var pool = new ObjectPool<PoolProbe>(policy);

            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(instance.transform.parent, Is.Null);
            Assert.That(instance.gameObject.activeSelf, Is.True);

            handle.Dispose();

            Assert.That(instance.transform.parent, Is.Not.Null);
            Assert.That(instance.gameObject.activeSelf, Is.False);

            var root = instance.transform.parent;
            UnityEngine.Object.DestroyImmediate(instance.gameObject);
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }

        [Test]
        public void Return_AfterPoolDisposed_DoesNotThrowAndDestroysInstance()
        {
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);
            var pool = new ObjectPool<PoolProbe>(policy);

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
