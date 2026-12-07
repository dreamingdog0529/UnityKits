using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Pooling.VContainer;
using VContainer;

namespace UnityKits.Pooling.Tests
{
    public sealed class PrefabPoolPolicyPlayModeTests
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
                UnityEngine.Object.Destroy(_prefabObject);
            }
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
        public IEnumerator Rent_WithVContainerPolicy_InjectsBeforeFirstOnEnable()
        {
            var builder = new ContainerBuilder();
            builder.Register<PoolProbeService>(Lifetime.Singleton);
            using var container = builder.Build();

            using var pool = new ObjectPool<PoolProbe>(new VContainerPrefabPoolPolicy<PoolProbe>(container, _prefab));

            var handle = pool.Rent();
            var instance = handle.Value;
            yield return null;

            Assert.That(instance.Service, Is.Not.Null);
            Assert.That(instance.InjectedBeforeAwake, Is.True);
            Assert.That(instance.InjectedBeforeFirstEnable, Is.True);

            handle.Dispose();
        }

        [UnityTest]
        public IEnumerator RegisterPrefabPool_ResolvesPrewarmedInjectedPool()
        {
            var builder = new ContainerBuilder();
            builder.Register<PoolProbeService>(Lifetime.Singleton);
            builder.RegisterPrefabPool(_prefab).WithMaxCapacity(8).WithPrewarm(2);
            using var container = builder.Build();

            var pool = container.Resolve<ObjectPool<PoolProbe>>();
            Assert.That(pool.CountInactive, Is.EqualTo(2));
            Assert.That(pool.MaxCapacity, Is.EqualTo(8));

            using var handle = pool.Rent();
            var instance = handle.Value;
            yield return null;

            Assert.That(instance.Service, Is.Not.Null);
            Assert.That(instance.InjectedBeforeAwake, Is.True);
            Assert.That(instance.InjectedBeforeFirstEnable, Is.True);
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
