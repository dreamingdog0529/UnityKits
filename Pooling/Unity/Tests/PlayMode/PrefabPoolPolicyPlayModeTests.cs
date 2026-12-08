using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Pooling.Tests
{
    public sealed class PrefabPoolPolicyPlayModeTests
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
                    UnityEngine.Object.Destroy(obj);
                }
            }

            _cleanupObjects.Clear();
        }

        private GameObject Track(GameObject obj)
        {
            _cleanupObjects.Add(obj);
            return obj;
        }

        [UnityTest]
        public IEnumerator Rent_FirstTime_FiresAwakeThenOnEnable()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            yield return null;

            Assert.That(instance.AwakeCount, Is.EqualTo(1));
            Assert.That(instance.OnEnableCount, Is.EqualTo(1));

            handle.Dispose();
            yield return null;

            Assert.That(instance.OnDisableCount, Is.EqualTo(1));

            var second = pool.Rent();
            yield return null;

            Assert.That(second.Value, Is.SameAs(instance));
            Assert.That(instance.AwakeCount, Is.EqualTo(1));
            Assert.That(instance.OnEnableCount, Is.EqualTo(2));

            second.Dispose();
        }

        [UnityTest]
        public IEnumerator IPoolable_InvokesHooksWithExpectedActiveTimingInPlayMode()
        {
            var poolablePrefabObject = Track(new GameObject("PoolablePrefab"));
            var poolablePrefab = poolablePrefabObject.AddComponent<PoolableProbe>();
            poolablePrefabObject.SetActive(false);

            using var pool = new ObjectPool<PoolableProbe>(new PrefabPoolPolicy<PoolableProbe>(poolablePrefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            yield return null;

            Assert.That(instance.RentCount, Is.EqualTo(1));
            Assert.That(instance.WasActiveOnRent, Is.True);
            Assert.That(instance.gameObject.activeSelf, Is.True);

            handle.Return();
            yield return null;

            Assert.That(instance.ReturnCount, Is.EqualTo(1));
            Assert.That(instance.WasActiveOnReturn, Is.True);
            Assert.That(instance.gameObject.activeSelf, Is.False);
        }

        [UnityTest]
        public IEnumerator ChildAnimatorWithNullController_RentAndReturnSucceedsInPlayMode()
        {
            var child = new GameObject("AnimatorChild");
            child.transform.SetParent(_prefabObject.transform, false);
            child.AddComponent<Animator>();

            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab, resetAnimators: true));

            var handle = pool.Rent();
            yield return null;

            Assert.DoesNotThrow(() => handle.Return());
            yield return null;

            Assert.That(pool.CountInactive, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator Return_WhenRentedInstanceDestroyedExternally_DoesNotThrowInPlayMode()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            UnityEngine.Object.Destroy(instance.gameObject);
            yield return null;

            Assert.That(instance == null, Is.True);
            Assert.DoesNotThrow(() => handle.Return());
            Assert.That(pool.CountActive, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Rent_WhenInactiveInstanceDestroyedExternally_ThrowsAndAllowsSubsequentRent()
        {
            using var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            handle.Return();

            UnityEngine.Object.Destroy(instance.gameObject);
            yield return null;

            Assert.That(instance == null, Is.True);
            Assert.Throws<InvalidOperationException>(() => _ = pool.Rent());
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));

            using var fresh = pool.Rent();
            yield return null;
            Assert.That(fresh.Value != null, Is.True);
        }

        [UnityTest]
        public IEnumerator PoolDispose_DestroysInactiveInstances()
        {
            var pool = new ObjectPool<PoolProbe>(new PrefabPoolPolicy<PoolProbe>(_prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            handle.Dispose();

            pool.Dispose();
            yield return null;

            Assert.That(instance == null, Is.True);
        }

        [UnityTest]
        public IEnumerator PolicyDispose_DestroysAutoCreatedInactiveRoot()
        {
            var policy = new PrefabPoolPolicy<PoolProbe>(_prefab);

            var instance = policy.Create();
            var root = instance.transform.parent;
            Assert.That(root, Is.Not.Null);

            policy.OnDestroy(instance);
            policy.Dispose();
            yield return null;

            Assert.That(root == null, Is.True);
        }
    }
}
