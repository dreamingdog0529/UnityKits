using System;
using NUnit.Framework;

namespace UnityKits.Pooling.Tests
{
    public sealed class PoolAllocationTests
    {
        private sealed class Item { }

        private sealed class CountingPolicy : IPooledObjectPolicy<Item>
        {
            public Item Create() => new();

            public void OnRent(Item item) { }

            public void OnReturn(Item item) { }

            public void OnDestroy(Item item) { }
        }

        [Test]
        public void RentAndReturn_InSteadyState_AllocatesZeroBytes()
        {
            using var pool = new ObjectPool<Item>(new CountingPolicy(), maxCapacity: 16);
            pool.Prewarm(16);

            for (var i = 0; i < 100; i++)
            {
                var warmup = pool.Rent();
                warmup.Dispose();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++)
            {
                var handle = pool.Rent();
                handle.Dispose();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
