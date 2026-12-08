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
        private static readonly int[] _expectedZero = { 0 };
        private static readonly int[] _expectedTwo = { 2 };
        private static readonly int[] _expectedOneThenZero = { 1, 0 };
        private static readonly int[] _expectedZeroThenOne = { 0, 1 };
        private static readonly int[] _expectedTwoThenZero = { 2, 0 };
        private static readonly int[] _expectedActivePeakTwo = { 1, 2, 1, 0 };
        private static readonly int[] _expectedInactiveReentrant = { 1, 0, 1 };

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

        [Test]
        public void ObserveStats_WithTake1_SynchronouslyDetachesAndReceivesOnlyInitial()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(2).Build();
            var received = new List<PoolStats>();
            var completed = false;

            using var sub = pool.ObserveStats(replayCurrent: true)
                .Take(1)
                .Subscribe(s => received.Add(s), _ => completed = true);

            var handle = pool.Rent();
            handle.Return();
            pool.Clear();

            Assert.That(completed, Is.True);
            Assert.That(received.Count, Is.EqualTo(1));
            Assert.That(received[0].CountInactive, Is.EqualTo(2));
        }

        [Test]
        public void ObserveCountActiveAndInactive_WithTake1_SynchronouslyDetaches()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(2).Build();
            var activeValues = new List<int>();
            var inactiveValues = new List<int>();
            var activeCompleted = false;
            var inactiveCompleted = false;

            using var activeSub = pool.ObserveCountActive(replayCurrent: true)
                .Take(1)
                .Subscribe(v => activeValues.Add(v), _ => activeCompleted = true);
            using var inactiveSub = pool.ObserveCountInactive(replayCurrent: true)
                .Take(1)
                .Subscribe(v => inactiveValues.Add(v), _ => inactiveCompleted = true);

            var handle = pool.Rent();
            handle.Return();
            pool.Clear();

            Assert.That(activeCompleted, Is.True);
            Assert.That(inactiveCompleted, Is.True);
            Assert.That(activeValues, Is.EqualTo(_expectedZero));
            Assert.That(inactiveValues, Is.EqualTo(_expectedTwo));
        }

        [Test]
        public void ObserveStats_ReentrantRentDuringReplay_PreservesOrderWithoutDroppingEvents()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(1).Build();
            var receivedActive = new List<int>();
            PooledHandle<Item> reentrantHandle = default;
            var didRent = false;

            using var sub = pool.ObserveStats(replayCurrent: true)
                .Subscribe(stats =>
                {
                    receivedActive.Add(stats.CountActive);
                    if (!didRent)
                    {
                        didRent = true;
                        reentrantHandle = pool.Rent();
                    }
                });

            Assert.That(receivedActive, Is.EqualTo(_expectedZeroThenOne));
            Assert.That(reentrantHandle.IsValid, Is.True);

            reentrantHandle.Return();

            Assert.That(receivedActive, Is.EqualTo(_expectedActive));
        }

        [Test]
        public void ObserveCountActive_ReentrantRentDuringReplay_UpdatesLastValueAndEmitsInOrder()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(1).Build();
            var received = new List<int>();
            PooledHandle<Item> reentrantHandle = default;
            var didRent = false;

            using var sub = pool.ObserveCountActive(replayCurrent: true)
                .Subscribe(value =>
                {
                    received.Add(value);
                    if (!didRent)
                    {
                        didRent = true;
                        reentrantHandle = pool.Rent();
                    }
                });

            Assert.That(received, Is.EqualTo(_expectedZeroThenOne));

            reentrantHandle.Return();

            Assert.That(received, Is.EqualTo(_expectedActive));
        }

        [Test]
        public void ObserveStats_SelfDisposeInsideOnNext_StopsFurtherNotifications()
        {
            using var pool = ObjectPool.Create<Item>().Build();
            var received = new List<int>();
            IDisposable? sub = null;

            sub = pool.ObserveStats(replayCurrent: false)
                .Subscribe(stats =>
                {
                    received.Add(stats.CountActive);
                    sub?.Dispose();
                });

            var first = pool.Rent();
            first.Return();
            using var second = pool.Rent();

            Assert.That(received, Is.EqualTo(_expectedSingleId));
        }

        [Test]
        public void ObserveRented_SelfDisposeInsideOnNext_StopsFurtherNotifications()
        {
            var nextId = 0;
            using var pool = ObjectPool.Create(() => new Item { Id = ++nextId }).Build();
            var received = new List<int>();
            IDisposable? sub = null;

            sub = pool.ObserveRented()
                .Subscribe(item =>
                {
                    received.Add(item.Id);
                    sub?.Dispose();
                });

            var first = pool.Rent();
            first.Return();
            using var second = pool.Rent();

            Assert.That(received, Is.EqualTo(_expectedSingleId));
        }

        [Test]
        public void ObserveStats_MultipleSubscribers_DisposingOneDoesNotAffectOthers()
        {
            using var pool = ObjectPool.Create<Item>().Build();
            var observable = pool.ObserveStats(replayCurrent: false);
            var firstLog = new List<int>();
            var secondLog = new List<int>();

            var sub1 = observable.Subscribe(s => firstLog.Add(s.CountActive));
            using var sub2 = observable.Subscribe(s => secondLog.Add(s.CountActive));

            var handle = pool.Rent();
            sub1.Dispose();
            handle.Return();

            Assert.That(firstLog, Is.EqualTo(_expectedSingleId));
            Assert.That(secondLog, Is.EqualTo(_expectedOneThenZero));
        }

        [Test]
        public void ObserveCountActiveAndInactive_WithoutReplay_FilterDistinctChangesAcrossOperations()
        {
            using var pool = ObjectPool.Create<Item>().WithMaxCapacity(1).WithPrewarm(1).Build();
            var activeValues = new List<int>();
            var inactiveValues = new List<int>();

            using var activeSub = pool.ObserveCountActive(replayCurrent: false).Subscribe(v => activeValues.Add(v));
            using var inactiveSub = pool.ObserveCountInactive(replayCurrent: false)
                .Subscribe(v => inactiveValues.Add(v));

            Assert.That(activeValues.Count, Is.EqualTo(0));
            Assert.That(inactiveValues.Count, Is.EqualTo(0));

            pool.TrimExcess(1);
            pool.Clear();
            Assert.That(activeValues.Count, Is.EqualTo(0));
            Assert.That(inactiveValues, Is.EqualTo(_expectedZero));

            var first = pool.Rent();
            var second = pool.Rent();
            first.Return();
            second.Return();

            Assert.That(activeValues, Is.EqualTo(_expectedActivePeakTwo));
            Assert.That(inactiveValues, Is.EqualTo(_expectedZeroThenOne));
        }

        [Test]
        public void ObserveStatsAndCountInactive_OnPoolDispose_NotifiesOnlyWhenItemsDestroyed()
        {
            var nonEmptyPool = ObjectPool.Create<Item>().WithPrewarm(2).Build();
            var nonEmptyStats = new List<PoolStats>();
            var nonEmptyInactive = new List<int>();
            using var sub1 = nonEmptyPool.ObserveStats(replayCurrent: false).Subscribe(s => nonEmptyStats.Add(s));
            using var sub2 = nonEmptyPool
                .ObserveCountInactive(replayCurrent: true)
                .Subscribe(v => nonEmptyInactive.Add(v));

            nonEmptyPool.Dispose();

            Assert.That(nonEmptyStats.Count, Is.EqualTo(1));
            Assert.That(nonEmptyStats[0].CountInactive, Is.EqualTo(0));
            Assert.That(nonEmptyStats[0].TotalDestroyed, Is.EqualTo(2));
            Assert.That(nonEmptyInactive, Is.EqualTo(_expectedTwoThenZero));

            var emptyPool = ObjectPool.Create<Item>().Build();
            var emptyStats = new List<PoolStats>();
            using var sub3 = emptyPool.ObserveStats(replayCurrent: false).Subscribe(s => emptyStats.Add(s));

            emptyPool.Dispose();

            Assert.That(emptyStats.Count, Is.EqualTo(0));
        }

        [Test]
        public void ObserveCountInactive_ReentrantRentDuringReplay_UpdatesLastValueAndEmitsInOrder()
        {
            using var pool = ObjectPool.Create<Item>().WithPrewarm(1).Build();
            var received = new List<int>();
            PooledHandle<Item> reentrantHandle = default;
            var didRent = false;

            using var sub = pool.ObserveCountInactive(replayCurrent: true)
                .Subscribe(value =>
                {
                    received.Add(value);
                    if (!didRent)
                    {
                        didRent = true;
                        reentrantHandle = pool.Rent();
                    }
                });

            Assert.That(received, Is.EqualTo(_expectedOneThenZero));

            reentrantHandle.Return();

            Assert.That(received, Is.EqualTo(_expectedInactiveReentrant));
        }
    }
}
