using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.AssetLoading;
using UnityKits.Pooling.AssetLoading;

namespace UnityKits.Pooling.Tests
{
    public sealed class AssetPoolPlayModeTests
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

        [UnityTest]
        public IEnumerator Dispose_WithOutstandingRental_LogsWarningAndDestroysInstanceOnReturn()
        {
            var created = new List<PoolProbe>();
            var pool = AssetPool<PoolProbe>.CreateAsync(_loader, "probe", prefab => new TrackingPolicy(prefab, created)).GetAwaiter().GetResult();

            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(created, Is.EqualTo(new[] { instance }));

            LogAssert.Expect(LogType.Warning, "AssetPool<PoolProbe> was disposed with 1 instance(s) still rented out. They are destroyed when returned.");
            pool.Dispose();

            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(instance == null, Is.False);

            handle.Dispose();
            yield return null;

            Assert.That(instance == null, Is.True);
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
                    UnityEngine.Object.Destroy(item.gameObject);
            }
        }
    }
}
