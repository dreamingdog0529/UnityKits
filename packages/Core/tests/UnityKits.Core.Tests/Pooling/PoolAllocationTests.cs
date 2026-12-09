using System;
using NUnit.Framework;

namespace UnityKits.Pooling.Tests
{
    [NonParallelizable]
    public sealed class PoolAllocationTests
    {
        private const int WarmupIterations = 1000;
        private const int MeasuredIterations = 1000;

        private sealed class Item { }

        private sealed class PoolableItem : IPoolable
        {
            public int Counter { get; set; }

            public void OnRent()
            {
                Counter++;
            }

            public void OnReturn()
            {
                Counter--;
            }
        }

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

            for (var i = 0; i < WarmupIterations; i++)
            {
                var warmup = pool.Rent();
                warmup.Dispose();
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                var handle = pool.Rent();
                handle.Dispose();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }

        [Test]
        public void TryRentAndReturn_WithStatsSubscriber_AllocatesZeroBytes()
        {
            using var pool = new ObjectPool<Item>(new CountingPolicy(), maxCapacity: 16);
            pool.Prewarm(16);
            var lastActive = 0;
            pool.StatsChanged += stats => lastActive = stats.CountActive;

            for (var i = 0; i < WarmupIterations; i++)
            {
                if (pool.TryRent(out var warmup))
                {
                    warmup.Dispose();
                }
            }

            var rentedCount = 0;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                if (pool.TryRent(out var handle))
                {
                    rentedCount++;
                    handle.Dispose();
                }
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(rentedCount, Is.EqualTo(MeasuredIterations));
            Assert.That(lastActive, Is.EqualTo(0));
            Assert.That(allocated, Is.EqualTo(0));
        }

        [Test]
        public void RentWithState_DelegatePolicyAndIPoolable_AllocatesZeroBytes()
        {
            using var pool = ObjectPool
                .Create(static () => new PoolableItem())
                .OnRent(static _ => { })
                .OnReturn(static _ => { })
                .WithMaxCapacity(16)
                .WithPrewarm(16)
                .Build();

            Action<PoolableItem, int> action = static (item, delta) => item.Counter += delta;
            Func<PoolableItem, int, int> func = static (item, delta) => item.Counter + delta;

            for (var i = 0; i < WarmupIterations; i++)
            {
                pool.Rent(1, action);
                _ = pool.Rent(2, func);
            }

            var total = 0;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                pool.Rent(0, action);
                total += pool.Rent(2, func);
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(total, Is.GreaterThan(0));
            Assert.That(allocated, Is.EqualTo(0));
        }

        [Test]
        public void RentAndReturn_WithRentedAndReturnedSubscribers_AllocatesZeroBytes()
        {
            using var pool = new ObjectPool<Item>(new CountingPolicy(), maxCapacity: 16);
            pool.Prewarm(16);
            var rentedEvents = 0;
            var returnedEvents = 0;
            pool.Rented += _ => rentedEvents++;
            pool.Returned += _ => returnedEvents++;

            for (var i = 0; i < WarmupIterations; i++)
            {
                var warmup = pool.Rent();
                warmup.Dispose();
            }

            var startRented = rentedEvents;
            var startReturned = returnedEvents;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < MeasuredIterations; i++)
            {
                var handle = pool.Rent();
                handle.Dispose();
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(rentedEvents - startRented, Is.EqualTo(MeasuredIterations));
            Assert.That(returnedEvents - startReturned, Is.EqualTo(MeasuredIterations));
            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
