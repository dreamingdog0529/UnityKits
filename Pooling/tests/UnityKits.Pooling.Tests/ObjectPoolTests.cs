using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Pooling.Tests
{
    public sealed class ObjectPoolTests
    {
        private static readonly string[] _prewarmCalls = { "Create:1", "Create:2" };
        private static readonly string[] _overflowCalls =
        {
            "Create:1",
            "OnRent:1",
            "Create:2",
            "OnRent:2",
            "OnReturn:1",
            "OnReturn:2",
            "OnDestroy:2",
        };
        private static readonly string[] _createAndRentCalls = { "Create:1", "OnRent:1" };
        private static readonly string[] _createAndRentTwiceCalls =
        {
            "Create:1",
            "OnRent:1",
            "OnReturn:1",
            "OnRent:1",
        };
        private static readonly string[] _returnedCalls = { "Create:1", "OnRent:1", "OnReturn:1" };
        private static readonly string[] _destroyedCalls = { "Create:1", "OnRent:1", "OnReturn:1", "OnDestroy:1" };
        private static readonly string[] _rentFailureCalls = { "Create:1", "OnRent:1", "OnDestroy:1" };
        private static readonly string[] _fluentEvents = { "OnRent", "OnReturn", "OnDestroy" };
        private static readonly string[] _extraCallbackEvents = { "ExtraRent:1", "ExtraReturn:1", "ExtraDestroy:1" };
        private static readonly Type[] _exportedTypes =
        {
            typeof(IPoolable),
            typeof(IPooledObjectPolicy<>),
            typeof(ObjectPool),
            typeof(ObjectPool<>),
            typeof(ObjectPoolBuilder<>),
            typeof(PooledHandle<>),
            typeof(PoolStats),
        };

        private sealed class Item
        {
            public Item()
                : this(0) { }

            public Item(int id)
            {
                Id = id;
            }

            public int Id { get; }
        }

        private sealed class PoolableItem : IPoolable
        {
            public int RentCount { get; private set; }

            public int ReturnCount { get; private set; }

            public void OnRent()
            {
                RentCount++;
            }

            public void OnReturn()
            {
                ReturnCount++;
            }
        }

        private sealed class RecordingPolicy : IPooledObjectPolicy<Item>, IDisposable
        {
            private int _nextId;

            public List<string> Calls { get; } = new();

            public bool Disposed { get; private set; }

            public bool ThrowOnRent { get; set; }

            public bool ThrowOnReturn { get; set; }

            public bool ThrowOnDestroy { get; set; }

            public Item Create()
            {
                var item = new Item(++_nextId);
                Calls.Add($"Create:{item.Id}");
                return item;
            }

            public void OnRent(Item item)
            {
                Calls.Add($"OnRent:{item.Id}");
                if (ThrowOnRent)
                {
                    throw new InvalidOperationException("OnRent failed (injected).");
                }
            }

            public void OnReturn(Item item)
            {
                Calls.Add($"OnReturn:{item.Id}");
                if (ThrowOnReturn)
                {
                    throw new InvalidOperationException("OnReturn failed (injected).");
                }
            }

            public void OnDestroy(Item item)
            {
                Calls.Add($"OnDestroy:{item.Id}");
                if (ThrowOnDestroy)
                {
                    throw new InvalidOperationException("OnDestroy failed (injected).");
                }
            }

            public void Dispose()
            {
                Disposed = true;
            }
        }

        private sealed class NullCreatePolicy : IPooledObjectPolicy<Item>
        {
            public Item Create() => null!;

            public void OnRent(Item item) { }

            public void OnReturn(Item item) { }

            public void OnDestroy(Item item) { }
        }

        [Test]
        public void PublicSurface_ExportsExpectedCoreTypes()
        {
            var exported = typeof(ObjectPool<>).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_exportedTypes));
        }

        [Test]
        public void Constructor_InvalidArguments_Throw()
        {
            var policy = new RecordingPolicy();

            Assert.Throws<ArgumentNullException>(() => _ = new ObjectPool<Item>(null!));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ObjectPool<Item>(policy, maxCapacity: -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ObjectPool<Item>(policy, maxActive: 0));
        }

        [Test]
        public void Rent_OnEmptyPool_CallsCreateThenOnRentAndUpdatesStats()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            using var handle = pool.Rent();

            Assert.That(policy.Calls, Is.EqualTo(_createAndRentCalls));
            Assert.That(handle.IsValid, Is.True);
            Assert.That(handle.Value.Id, Is.EqualTo(1));
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.CountAll, Is.EqualTo(1));
            Assert.That(pool.PeakActive, Is.EqualTo(1));
            Assert.That(pool.TotalRented, Is.EqualTo(1));
            Assert.That(pool.TotalCreated, Is.EqualTo(1));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(0));
        }

        [Test]
        public void Rent_WhenCreateReturnsNull_ThrowsInvalidOperationExceptionAndDoesNotCountActive()
        {
            using var pool = new ObjectPool<Item>(new NullCreatePolicy());

            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalCreated, Is.EqualTo(0));
        }

        [Test]
        public void Rent_AfterReturn_ReusesInstanceWithoutCreate()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var first = pool.Rent();
            var item = first.Value;
            first.Dispose();

            using var second = pool.Rent();

            Assert.That(second.Value, Is.SameAs(item));
            Assert.That(policy.Calls, Is.EqualTo(_createAndRentTwiceCalls));
            Assert.That(pool.TotalRented, Is.EqualTo(2));
            Assert.That(pool.TotalCreated, Is.EqualTo(1));
        }

        [Test]
        public void MaxActive_EnforcesLimitOnRentAndTryRent()
        {
            using var pool = ObjectPool.Create<Item>().WithMaxActive(2).Build();

            Assert.That(pool.TryRent(out var first), Is.True);
            Assert.That(pool.TryRent(out var second), Is.True);
            Assert.That(pool.TryRent(out var third), Is.False);
            Assert.That(third.IsValid, Is.False);
            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.That(pool.PeakActive, Is.EqualTo(2));

            first.Return();
            Assert.That(pool.TryRent(out var fourth), Is.True);
            Assert.That(fourth.IsValid, Is.True);

            second.Return();
            fourth.Return();
        }

        [Test]
        public void TryRent_AfterDispose_ReturnsFalse()
        {
            var pool = ObjectPool.Create<Item>().Build();
            pool.Dispose();

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(pool.TryRent(out var handle), Is.False);
            Assert.That(handle.IsValid, Is.False);
        }

        [Test]
        public void ScopedRent_ActionAndFunc_AutomaticallyReturnEvenOnException()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var rentedId = pool.Rent(item => item.Id);
            Assert.That(rentedId, Is.EqualTo(1));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            var observedId = 0;
            pool.Rent(item => observedId = item.Id);
            Assert.That(observedId, Is.EqualTo(1));
            Assert.That(pool.CountActive, Is.EqualTo(0));

            Assert.Throws<InvalidOperationException>(() =>
                pool.Rent((Action<Item>)(_ => throw new InvalidOperationException("boom")))
            );
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            Assert.Throws<ArgumentNullException>(() => pool.Rent((Action<Item>)null!));
            Assert.Throws<ArgumentNullException>(() => pool.Rent((Func<Item, int>)null!));
        }

        [Test]
        public void Prewarm_ReturnsPoolAndCreatesUpToMaxCapacityWithoutRentOrReturn()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 2);

            var returned = pool.Prewarm(5);

            Assert.That(returned, Is.SameAs(pool));
            Assert.That(pool.CountInactive, Is.EqualTo(2));
            Assert.That(policy.Calls, Is.EqualTo(_prewarmCalls));
        }

        [Test]
        public void Prewarm_NegativeCount_ThrowsArgumentOutOfRangeException()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            Assert.Throws<ArgumentOutOfRangeException>(() => pool.Prewarm(-1));
        }

        [Test]
        public void TrimExcess_DestroysOnlyExcessInactiveItemsAndReturnsPool()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 8).Prewarm(5);

            var returned = pool.TrimExcess(2);

            Assert.That(returned, Is.SameAs(pool));
            Assert.That(pool.CountInactive, Is.EqualTo(2));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(3));

            pool.TrimExcess(5);
            Assert.That(pool.CountInactive, Is.EqualTo(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => pool.TrimExcess(-1));
        }

        [Test]
        public void Return_WhenCapacityIsFull_CallsOnReturnThenOnDestroy()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 1);

            var first = pool.Rent();
            var second = pool.Rent();
            first.Dispose();
            second.Dispose();

            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(1));
            Assert.That(policy.Calls, Is.EqualTo(_overflowCalls));
        }

        [Test]
        public void Return_TwiceFromSameHandle_IsNoOpTheSecondTime()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            handle.Dispose();
            handle.Dispose();

            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(policy.Calls, Is.EqualTo(_returnedCalls));
        }

        [Test]
        public void Clear_DestroysInactiveInstancesAndPoolStaysUsable()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            handle.Dispose();
            var returned = pool.Clear();

            Assert.That(returned, Is.SameAs(pool));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(policy.Calls, Is.EqualTo(_destroyedCalls));

            using var next = pool.Rent();
            Assert.That(next.Value.Id, Is.EqualTo(2));
        }

        [Test]
        public void Dispose_DestroysInactiveInstancesAndDisposesPolicy()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            handle.Dispose();
            pool.Dispose();
            pool.Dispose();

            Assert.That(policy.Calls, Is.EqualTo(_destroyedCalls));
            Assert.That(policy.Disposed, Is.True);
        }

        [Test]
        public void RentPrewarmClearAndTrimExcess_AfterDispose_ThrowObjectDisposedException()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy);
            pool.Dispose();

            Assert.Throws<ObjectDisposedException>(() => pool.Rent());
            Assert.Throws<ObjectDisposedException>(() => pool.Prewarm(1));
            Assert.Throws<ObjectDisposedException>(() => pool.Clear());
            Assert.Throws<ObjectDisposedException>(() => pool.TrimExcess(0));
        }

        [Test]
        public void Return_AfterPoolDisposed_CallsOnReturnThenOnDestroy()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            pool.Dispose();
            handle.Dispose();

            Assert.That(policy.Calls, Is.EqualTo(_destroyedCalls));
            Assert.That(pool.CountActive, Is.EqualTo(0));
        }

        [Test]
        public void Rent_WhenOnRentThrows_CallsOnDestroyAndRethrows()
        {
            var policy = new RecordingPolicy { ThrowOnRent = true };
            using var pool = new ObjectPool<Item>(policy);

            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.That(policy.Calls, Is.EqualTo(_rentFailureCalls));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void Rent_WhenOnRentThrowsForPrewarmedItem_CallsOnDestroyAndRethrows()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy).Prewarm(1);
            policy.ThrowOnRent = true;

            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.That(policy.Calls, Is.EqualTo(_rentFailureCalls));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void Return_WhenOnReturnThrows_CallsOnDestroyAndRethrows()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            policy.ThrowOnReturn = true;

            Assert.Throws<InvalidOperationException>(() => handle.Dispose());
            Assert.That(policy.Calls, Is.EqualTo(_destroyedCalls));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void Dispose_WhenOnDestroyThrows_StillDisposesPolicy()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy);

            var handle = pool.Rent();
            handle.Dispose();
            policy.ThrowOnDestroy = true;

            Assert.Throws<InvalidOperationException>(() => pool.Dispose());
            Assert.That(policy.Disposed, Is.True);
        }

        [Test]
        public void FluentBuilder_WithFactoryAndCallbacksAndIPoolable_WorksEndToEnd()
        {
            var events = new List<string>();
            using var pool = ObjectPool
                .Create(() => new PoolableItem())
                .OnRent(_ => events.Add("OnRent"))
                .OnReturn(_ => events.Add("OnReturn"))
                .OnDestroy(_ => events.Add("OnDestroy"))
                .WithMaxCapacity(2)
                .WithMaxActive(4)
                .WithPrewarm(1)
                .Build();

            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(pool.MaxCapacity, Is.EqualTo(2));
            Assert.That(pool.MaxActive, Is.EqualTo(4));

            var handle = pool.Rent();
            var item = handle.Value;
            Assert.That(item.RentCount, Is.EqualTo(1));
            Assert.That(item.ReturnCount, Is.EqualTo(0));

            handle.Return();
            Assert.That(item.ReturnCount, Is.EqualTo(1));

            pool.Clear();
            Assert.That(events, Is.EqualTo(_fluentEvents));
        }

        [Test]
        public void FluentBuilder_WithPolicyAndExtraCallbacks_ComposesAndDisposesInnerPolicy()
        {
            var policy = new RecordingPolicy();
            var extraEvents = new List<string>();

            var pool = ObjectPool
                .Create(policy)
                .OnRent(item => extraEvents.Add($"ExtraRent:{item.Id}"))
                .OnReturn(item => extraEvents.Add($"ExtraReturn:{item.Id}"))
                .OnDestroy(item => extraEvents.Add($"ExtraDestroy:{item.Id}"))
                .Build();

            var handle = pool.Rent();
            handle.Dispose();
            pool.Dispose();

            Assert.That(policy.Disposed, Is.True);
            Assert.That(extraEvents, Is.EqualTo(_extraCallbackEvents));
        }

        [Test]
        public void Events_StatsChangedRentedAndReturned_FireWithAccurateValues()
        {
            var statsLog = new List<PoolStats>();
            var rentedItems = new List<Item>();
            var returnedItems = new List<Item>();

            using var pool = new ObjectPool<Item>(new RecordingPolicy(), maxCapacity: 4);
            pool.StatsChanged += s => statsLog.Add(s);
            pool.Rented += item => rentedItems.Add(item);
            pool.Returned += item => returnedItems.Add(item);

            pool.Prewarm(2);
            var h = pool.Rent();
            var item = h.Value;
            h.Return();
            pool.TrimExcess(1);
            pool.Clear();

            Assert.That(rentedItems, Is.EqualTo(new[] { item }));
            Assert.That(returnedItems, Is.EqualTo(new[] { item }));
            Assert.That(statsLog.Count, Is.EqualTo(5));
            Assert.That(statsLog[0].CountInactive, Is.EqualTo(2));
            Assert.That(statsLog[1].CountActive, Is.EqualTo(1));
            Assert.That(statsLog[1].CountInactive, Is.EqualTo(1));
            Assert.That(statsLog[2].CountActive, Is.EqualTo(0));
            Assert.That(statsLog[2].CountInactive, Is.EqualTo(2));
            Assert.That(statsLog[3].CountInactive, Is.EqualTo(1));
            Assert.That(statsLog[4].CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void PoolStats_ValueEquality_Works()
        {
            var a = new PoolStats(1, 2, 10, 20, 3, 4, 5, 6);
            var b = new PoolStats(1, 2, 10, 20, 3, 4, 5, 6);
            var c = new PoolStats(2, 2, 10, 20, 3, 4, 5, 6);

            Assert.That(a == b, Is.True);
            Assert.That(a != c, Is.True);
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.CountAll, Is.EqualTo(3));
        }
    }
}
