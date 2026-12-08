using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Pooling.Tests
{
    public sealed class PrefabPoolPolicyEditModeTests
    {
        private readonly List<GameObject> _cleanupObjects = new();
        private GameObject _prefabObject = null!;
        private PoolProbe _prefab = null!;

        [SetUp]
        public void SetUp()
        {
            _prefabObject = Track(new GameObject("ProbePrefab"));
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
        public void Constructor_NullPrefab_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new PrefabPoolPolicy<PoolProbe>(null!));
        }

        [Test]
        public void Constructor_DestroyedPrefab_ThrowsArgumentNullException()
        {
            var tempObject = new GameObject("DestroyedPrefab");
            var destroyedPrefab = tempObject.AddComponent<PoolProbe>();
            UnityEngine.Object.DestroyImmediate(tempObject);

            Assert.Throws<ArgumentNullException>(() => _ = new PrefabPoolPolicy<PoolProbe>(destroyedPrefab));
        }

        [Test]
        public void Constructor_ActiveInactiveParent_ThrowsArgumentException()
        {
            var activeParent = Track(new GameObject("ActiveParent"));

            Assert.Throws<ArgumentException>(() =>
                _ = new PrefabPoolPolicy<PoolProbe>(_prefab, inactiveParent: activeParent.transform)
            );
        }

        [Test]
        public void Constructor_InactiveParentActiveSelfUnderInactiveGrandparent_ThrowsArgumentException()
        {
            var grandParent = Track(new GameObject("InactiveGrandParent"));
            grandParent.SetActive(false);
            var child = new GameObject("ActiveSelfChild");
            child.transform.SetParent(grandParent.transform, false);

            Assert.That(child.activeSelf, Is.True);
            Assert.That(child.activeInHierarchy, Is.False);
            Assert.Throws<ArgumentException>(() =>
                _ = new PrefabPoolPolicy<PoolProbe>(_prefab, inactiveParent: child.transform)
            );
        }

        [Test]
        public void ExternalInactiveParent_IsNotDestroyedWhenPolicyDisposed()
        {
            var externalParent = Track(new GameObject("ExternalInactiveParent"));
            externalParent.SetActive(false);

            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab, inactiveParent: externalParent.transform);
            using (var pool = new ObjectPool<PoolProbe>(policy))
            {
                pool.Prewarm(1);
            }

            Assert.That((bool)externalParent, Is.True);
            Assert.That(externalParent!.transform.childCount, Is.EqualTo(0));
        }

        [Test]
        public void Create_AfterPolicyDisposed_ThrowsObjectDisposedException()
        {
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);
            policy.Dispose();

            Assert.Throws<ObjectDisposedException>(() => _ = policy.Create());
        }

        [Test]
        public void Create_AfterPrefabDestroyed_ThrowsInvalidOperationException()
        {
            using var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);
            UnityEngine.Object.DestroyImmediate(_prefabObject);

            Assert.Throws<InvalidOperationException>(() => _ = policy.Create());
        }

        [Test]
        public void FluentBuilder_CreatesConfiguredPoolWithCustomInactiveRootName()
        {
            var activeRoot = Track(new GameObject("ActiveRoot"));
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

        [Test]
        public void Create_ReturnsInstanceUnderInactiveParent()
        {
            using var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);

            var instance = policy.Create();
            Track(instance.gameObject);
            var root = instance.transform.parent;

            Assert.That(instance, Is.Not.SameAs(_prefab));
            Assert.That(root, Is.Not.Null);
            Assert.That(root.gameObject.activeSelf, Is.False);
            Assert.That(instance.gameObject.activeInHierarchy, Is.False);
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
        public void IPoolable_InvokesOnRentAndOnReturnWithExpectedActiveState()
        {
            var poolablePrefabObject = Track(new GameObject("PoolablePrefab"));
            var poolablePrefab = poolablePrefabObject.AddComponent<PoolableProbe>();
            poolablePrefabObject.SetActive(false);

            using var pool = new ObjectPool<PoolableProbe>(new PrefabPoolPolicy<PoolableProbe>(poolablePrefab));

            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(instance.RentCount, Is.EqualTo(1));
            Assert.That(instance.WasActiveOnRent, Is.True);
            Assert.That(instance.gameObject.activeSelf, Is.True);

            handle.Return();

            Assert.That(instance.ReturnCount, Is.EqualTo(1));
            Assert.That(instance.WasActiveOnReturn, Is.True);
            Assert.That(instance.gameObject.activeSelf, Is.False);
            Assert.That(instance.Events, Is.EqualTo(new[] { "OnRent:True", "OnReturn:True" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ChildAnimatorWithNullController_ReturnDoesNotThrow(bool resetAnimators)
        {
            var child = new GameObject("AnimatorChild");
            child.transform.SetParent(_prefabObject.transform, false);
            var animator = child.AddComponent<Animator>();
            Assert.That(animator.runtimeAnimatorController, Is.Null);

            using var pool = new ObjectPool<PoolProbe>(
                new PrefabPoolPolicy<PoolProbe>(_prefab, resetAnimators: resetAnimators)
            );

            var handle = pool.Rent();
            var instance = handle.Value;
            Assert.That(instance.GetComponentInChildren<Animator>(true), Is.Not.Null);

            Assert.DoesNotThrow(() => handle.Return());
            Assert.That(instance.gameObject.activeSelf, Is.False);
            Assert.That(pool.CountInactive, Is.EqualTo(1));
        }

        [Test]
        public void Return_WhenRentedInstanceExternallyDestroyed_DoesNotThrow()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            UnityEngine.Object.DestroyImmediate(instance.gameObject);

            Assert.DoesNotThrow(() => handle.Return());
            Assert.That(pool.CountActive, Is.EqualTo(0));
        }

        [Test]
        public void Rent_WhenInactiveInstanceExternallyDestroyed_ThrowsAndCleansUpSlot()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            handle.Return();

            UnityEngine.Object.DestroyImmediate(instance.gameObject);

            Assert.Throws<InvalidOperationException>(() => _ = pool.Rent());
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));

            using var fresh = pool.Rent();
            Assert.That(fresh.Value != null, Is.True);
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
            var activeRoot = Track(new GameObject("ActiveRoot"));
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab, activeParent: activeRoot.transform);
            var pool = new ObjectPool<PoolProbe>(policy);

            var handle = pool.Rent();
            var instance = handle.Value;
            Track(instance.gameObject);
            Assert.That(instance.transform.parent, Is.SameAs(activeRoot.transform));

            policy.Dispose();
            handle.Dispose();

            Assert.That(instance.transform.parent, Is.SameAs(activeRoot.transform));
            Assert.That(instance.gameObject.activeSelf, Is.False);
        }
    }
}
