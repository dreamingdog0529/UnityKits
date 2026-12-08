using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.Pooling.VContainer;
using VContainer;

namespace UnityKits.Pooling.VContainer.Tests.PlayMode
{
    public sealed class PoolingVContainerPlayModeTests
    {
        private readonly List<GameObject> _cleanupObjects = new();
        private GameObject _prefabObject = null!;
        private InjectablePoolProbe _prefab = null!;

        [SetUp]
        public void SetUp()
        {
            _prefabObject = Track(new GameObject("InjectableProbePrefab"));
            _prefab = _prefabObject.AddComponent<InjectablePoolProbe>();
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
        public IEnumerator Rent_WithVContainerPolicy_InjectsBeforeFirstOnEnable()
        {
            var builder = new ContainerBuilder();
            builder.Register<PoolProbeService>(Lifetime.Singleton);
            using var container = builder.Build();

            using var pool = new ObjectPool<InjectablePoolProbe>(
                new VContainerPrefabPoolPolicy<InjectablePoolProbe>(container, _prefab)
            );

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

            var pool = container.Resolve<ObjectPool<InjectablePoolProbe>>();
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
        public IEnumerator RegisterPrefabPool_AllOptionsAndContainerDispose_InjectsAndCleansUpResources()
        {
            var activeParent = Track(new GameObject("PlayModeActiveParent"));
            const string customRootName = "PlayModeVContainerPoolRoot";

            var builder = new ContainerBuilder();
            builder.Register<PoolProbeService>(Lifetime.Singleton);
            var configured = false;
            builder
                .RegisterPrefabPool(_prefab)
                .WithActiveParent(activeParent.transform)
                .WithInactiveRootName(customRootName)
                .WithResetAnimators(false)
                .WithMaxCapacity(4)
                .WithMaxActive(2)
                .WithPrewarm(1)
                .Configure(_ => configured = true);

            InjectablePoolProbe instance;
            Transform inactiveRoot;
            ObjectPool<InjectablePoolProbe> pool;

            using (var container = builder.Build())
            {
                pool = container.Resolve<ObjectPool<InjectablePoolProbe>>();
                Assert.That(configured, Is.True);
                Assert.That(pool.CountInactive, Is.EqualTo(1));
                Assert.That(pool.MaxCapacity, Is.EqualTo(4));
                Assert.That(pool.MaxActive, Is.EqualTo(2));

                var handle = pool.Rent();
                instance = handle.Value;
                yield return null;

                Assert.That(instance.Service, Is.Not.Null);
                Assert.That(instance.InjectedBeforeAwake, Is.True);
                Assert.That(instance.InjectedBeforeFirstEnable, Is.True);
                Assert.That(instance.transform.parent, Is.SameAs(activeParent.transform));

                handle.Return();
                inactiveRoot = instance.transform.parent;
                Assert.That(inactiveRoot, Is.Not.Null);
                Assert.That(inactiveRoot.name, Is.EqualTo(customRootName));
            }

            yield return null;

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(instance == null, Is.True);
            Assert.That(inactiveRoot == null, Is.True);
        }

        private sealed class PoolProbeService { }

        private sealed class InjectablePoolProbe : MonoBehaviour
        {
            public int AwakeCount { get; private set; }

            public int OnEnableCount { get; private set; }

            public bool InjectedBeforeAwake { get; private set; }

            public bool InjectedBeforeFirstEnable { get; private set; }

            [Inject]
            public PoolProbeService? Service { get; set; }

            private void Awake()
            {
                AwakeCount++;
                if (AwakeCount == 1)
                {
                    InjectedBeforeAwake = Service != null;
                }
            }

            private void OnEnable()
            {
                OnEnableCount++;
                if (OnEnableCount == 1)
                {
                    InjectedBeforeFirstEnable = Service != null;
                }
            }
        }
    }
}
