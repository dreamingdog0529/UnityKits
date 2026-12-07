using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Pooling.R3.Tests
{
    public sealed class PoolingR3ExtensionsTests
    {
        private static readonly int[] _expectedActive = { 0, 1, 0 };
        private static readonly int[] _expectedInactive = { 0, 2, 1, 2 };
        private static readonly int[] _expectedSingleId = { 1 };

        private sealed class Item
        {
            public int Id { get; set; }
        }

        [Test]
        public void NullPool_ThrowsArgumentNullException()
        {
            ObjectPool<Item> pool = null!;

            Assert.Throws<ArgumentNullException>(() => pool.ObserveStats());
            Assert.Throws<ArgumentNullException>(() => pool.ObserveCountActive());
            Assert.Throws<ArgumentNullException>(() => pool.ObserveCountInactive());
            Assert.Throws<ArgumentNullException>(() => pool.ObserveRented());
            Assert.Throws<ArgumentNullException>(() => pool.ObserveReturned());
        }

        [Test]
        public void ObserveStats_ReplaysCurrentAndTracksChanges()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(2).Build();
            var received = new List<PoolStats>();

            using var sub = pool.ObserveStats(replayCurrent: true).Subscribe(s => received.Add(s));

            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0].CountInactive, Is.EqualTo(2));

            var handle = pool.Rent();
            handle.Return();

            Assert.That(received.Count, Is.EqualTo(3));
            Assert.That(received[1].CountActive, Is.EqualTo(1));
            Assert.That(received[2].CountActive, Is.EqualTo(0));
            Assert.That(received[2].TotalRented, Is.EqualTo(1));
        }

        [Test]
        public void ObserveStats_WithoutReplay_EmitsOnlyFutureChanges()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(1).Build();
            var received = new List<PoolStats>();

            using var sub = pool.ObserveStats(replayCurrent: false).Subscribe(s => received.Add(s));

            Assert.That(received.Count, Is.EqualTo(0));

            using var handle = pool.Rent();
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0].CountActive, Is.EqualTo(1));
        }

        [Test]
        public void ObserveCountActiveAndInactive_EmitDistinctValuesAndStopAfterDispose()
        {
            using var pool = ObjectPool.Create<Item>().WithMaxCapacity(4).Build();
            var activeValues = new List<int>();
            var inactiveValues = new List<int>();

            var activeSub = pool.ObserveCountActive().Subscribe(v => activeValues.Add(v));
            var inactiveSub = pool.ObserveCountInactive().Subscribe(v => inactiveValues.Add(v));

            pool.Prewarm(2);
            var h = pool.Rent();
            h.Return();

            activeSub.Dispose();
            activeSub.Dispose();
            inactiveSub.Dispose();
            inactiveSub.Dispose();

            pool.Clear();

            Assert.That(activeValues, Is.EqualTo(_expectedActive));
            Assert.That(inactiveValues, Is.EqualTo(_expectedInactive));
        }

        [Test]
        public void ObserveRentedAndReturned_EmitItemsAndStopAfterDispose()
        {
            var nextId = 0;
            using var pool = ObjectPool.Create(() => new Item { Id = ++nextId }).Build();
            var rented = new List<int>();
            var returned = new List<int>();

            var rentSub = pool.ObserveRented().Subscribe(item => rented.Add(item.Id));
            var returnSub = pool.ObserveReturned().Subscribe(item => returned.Add(item.Id));

            var first = pool.Rent();
            first.Return();

            rentSub.Dispose();
            returnSub.Dispose();

            using var second = pool.Rent();

            Assert.That(rented, Is.EqualTo(_expectedSingleId));
            Assert.That(returned, Is.EqualTo(_expectedSingleId));
        }
    }
}
