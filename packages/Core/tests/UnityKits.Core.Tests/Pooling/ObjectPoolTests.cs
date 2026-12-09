using System;
using System.Collections.Generic;
using System.Linq;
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
        private static readonly string[] _overflowReturnedBeforeDestroyEvents =
        {
            "OnReturn:2",
            "Returned:2",
            "OnDestroy:2",
        };
        private static readonly string[] _disposedReturnedBeforeDestroyEvents =
        {
            "OnReturn:1",
            "Returned:1",
            "OnDestroy:1",
        };
        private static readonly string[] _callbackWrappingOrder =
        {
            "Create:1",
            "OnRent:1",
            "ExtraRent1:1",
            "ExtraRent2:1",
            "ExtraReturn1:1",
            "ExtraReturn2:1",
            "OnReturn:1",
            "ExtraDestroy1:1",
            "ExtraDestroy2:1",
            "OnDestroy:1",
        };
        private static readonly string[] _callbackWrappingDestroyExceptionOrder = { "ExtraDestroy:1", "OnDestroy:1" };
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

            public bool ThrowOnCreate { get; set; }

            public int? ThrowOnCreateCallNumber { get; set; }

            public bool ThrowOnRent { get; set; }

            public bool ThrowOnReturn { get; set; }

            public bool ThrowOnDestroy { get; set; }

            public HashSet<int>? ThrowOnDestroyIds { get; set; }

            public Action<Item>? OnRentHook { get; set; }

            public Action<Item>? OnDestroyHook { get; set; }

            public Item Create()
            {
                var next = _nextId + 1;
                if (ThrowOnCreate || ThrowOnCreateCallNumber == next)
                {
                    throw new InvalidOperationException($"Create failed at #{next} (injected).");
                }

                var item = new Item(++_nextId);
                Calls.Add($"Create:{item.Id}");
                return item;
            }

            public void OnRent(Item item)
            {
                Calls.Add($"OnRent:{item.Id}");
                OnRentHook?.Invoke(item);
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
                OnDestroyHook?.Invoke(item);
                if (ThrowOnDestroy || (ThrowOnDestroyIds is not null && ThrowOnDestroyIds.Contains(item.Id)))
                {
                    throw new InvalidOperationException($"OnDestroy:{item.Id} failed (injected).");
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
            var exported = typeof(ObjectPool<>)
                .Assembly.GetExportedTypes()
                .Where(t => t.Namespace == "UnityKits.Pooling")
                .ToArray();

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
        public void Prewarm_CreatesUpToMaxCapacityWithoutRentOrReturn()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 2);

            pool.Prewarm(5);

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
        public void TrimExcess_DestroysOnlyExcessInactiveItems()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 8);
            pool.Prewarm(5);

            pool.TrimExcess(2);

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
            pool.Clear();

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
            using var pool = new ObjectPool<Item>(policy);
            pool.Prewarm(1);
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

        [Test]
        public void Rent_ReentrantRentInsideOnRent_RespectsMaxActive()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4, maxActive: 1);
            var tryRentResult = true;
            var reentrantRentThrew = false;

            policy.OnRentHook = _ =>
            {
                tryRentResult = pool.TryRent(out var nestedHandle);
                Assert.That(nestedHandle.IsValid, Is.False);
                try
                {
                    pool.Rent();
                }
                catch (InvalidOperationException)
                {
                    reentrantRentThrew = true;
                }
            };

            using var handle = pool.Rent();

            Assert.That(tryRentResult, Is.False);
            Assert.That(reentrantRentThrew, Is.True);
            Assert.That(handle.IsValid, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.PeakActive, Is.EqualTo(1));
        }

        [Test]
        public void Rent_ReentrantRentInsideOnRent_WithRemainingCapacity_MaintainsCounts()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4, maxActive: 2);
            PooledHandle<Item> nestedHandle = default;
            var didNest = false;

            policy.OnRentHook = _ =>
            {
                if (!didNest)
                {
                    didNest = true;
                    nestedHandle = pool.Rent();
                }
            };

            var outerHandle = pool.Rent();

            Assert.That(outerHandle.IsValid, Is.True);
            Assert.That(nestedHandle.IsValid, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(2));
            Assert.That(pool.PeakActive, Is.EqualTo(2));

            nestedHandle.Return();
            outerHandle.Return();

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(2));
        }

        [Test]
        public void Rent_WhenPoolDisposedInsideOnRent_ThrowsObjectDisposedAndDestroysSlot()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            var statsNotifications = 0;
            pool.StatsChanged += _ => statsNotifications++;
            policy.OnRentHook = _ => pool.Dispose();

            Assert.Throws<ObjectDisposedException>(() => pool.Rent());

            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalRented, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(1));
            Assert.That(policy.Disposed, Is.True);
            Assert.That(policy.Calls, Is.EqualTo(_rentFailureCalls));
            Assert.That(statsNotifications, Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Rent_WhenRentedSubscriberThrows_RollsBackSlotAndRecoversMaxActive()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4, maxActive: 1);
            Action<Item> failingHandler = _ => throw new InvalidOperationException("Rented failed.");
            pool.Rented += failingHandler;

            Assert.Throws<InvalidOperationException>(() => pool.Rent());

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            pool.Rented -= failingHandler;
            using var handle = pool.Rent();

            Assert.That(handle.IsValid, Is.True);
            Assert.That(handle.Value.Id, Is.EqualTo(1));
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.TotalCreated, Is.EqualTo(1));
        }

        [Test]
        public void Rent_WhenStatsChangedSubscriberThrows_RollsBackSlotAndRecoversMaxActive()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4, maxActive: 1);
            var shouldThrow = true;
            pool.StatsChanged += _ =>
            {
                if (shouldThrow)
                {
                    shouldThrow = false;
                    throw new InvalidOperationException("StatsChanged failed.");
                }
            };

            Assert.Throws<InvalidOperationException>(() => pool.Rent());

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            using var handle = pool.Rent();
            Assert.That(handle.IsValid, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(1));
        }

        [Test]
        public void Rent_WhenRentedSubscriberThrowsWithZeroCapacity_DestroysSlotOnRollback()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 0, maxActive: 1);
            Action<Item> failingHandler = _ => throw new InvalidOperationException("Rented failed.");
            pool.Rented += failingHandler;

            Assert.Throws<InvalidOperationException>(() => pool.Rent());

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(1));

            pool.Rented -= failingHandler;
            using var handle = pool.Rent();
            Assert.That(handle.IsValid, Is.True);
        }

        [Test]
        public void Return_WhenCapacityIsFull_FiresReturnedBeforeOnDestroy()
        {
            var timeline = new List<string>();
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 1);
            pool.Returned += item => timeline.Add($"Returned:{item.Id}");
            policy.OnDestroyHook = item => timeline.Add($"OnDestroy:{item.Id}");

            var first = pool.Rent();
            var second = pool.Rent();
            first.Return();
            timeline.Clear();
            policy.Calls.Clear();

            second.Return();

            // Capture order of OnReturn -> Returned -> OnDestroy for the overflowed item.
            Assert.That(policy.Calls[0], Is.EqualTo("OnReturn:2"));
            var combined = new List<string> { policy.Calls[0] };
            combined.AddRange(timeline);
            Assert.That(combined, Is.EqualTo(_overflowReturnedBeforeDestroyEvents));
        }

        [Test]
        public void Return_AfterPoolDisposed_FiresReturnedBeforeOnDestroy()
        {
            var timeline = new List<string>();
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            pool.Returned += item => timeline.Add($"Returned:{item.Id}");
            policy.OnDestroyHook = item => timeline.Add($"OnDestroy:{item.Id}");

            var handle = pool.Rent();
            pool.Dispose();
            timeline.Clear();
            policy.Calls.Clear();

            handle.Return();

            Assert.That(policy.Calls[0], Is.EqualTo("OnReturn:1"));
            var combined = new List<string> { policy.Calls[0] };
            combined.AddRange(timeline);
            Assert.That(combined, Is.EqualTo(_disposedReturnedBeforeDestroyEvents));
        }

        [Test]
        public void Prewarm_WhenCreateThrowsMidway_KeepsCreatedItemsAndNotifiesStatsChanged()
        {
            var policy = new RecordingPolicy { ThrowOnCreateCallNumber = 2 };
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            var statsLog = new List<PoolStats>();
            pool.StatsChanged += s => statsLog.Add(s);

            Assert.Throws<InvalidOperationException>(() => pool.Prewarm(3));

            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(pool.TotalCreated, Is.EqualTo(1));
            Assert.That(statsLog.Count, Is.EqualTo(1));
            Assert.That(statsLog[0].CountInactive, Is.EqualTo(1));
        }

        [Test]
        public void Clear_WhenOnDestroyThrowsOnMultipleItems_DestroysAllThrowsAggregateAndNotifiesStats()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            pool.Prewarm(3);
            var statsLog = new List<PoolStats>();
            pool.StatsChanged += s => statsLog.Add(s);
            policy.ThrowOnDestroy = true;

            var ex = Assert.Throws<AggregateException>(() => pool.Clear());

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.InnerExceptions.Count, Is.EqualTo(3));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(3));
            Assert.That(statsLog.Count, Is.EqualTo(1));
            Assert.That(statsLog[0].CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void Clear_WhenOnDestroyThrowsOnSingleItem_DestroysAllAndRethrowsSingleException()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            pool.Prewarm(3);
            var statsLog = new List<PoolStats>();
            pool.StatsChanged += s => statsLog.Add(s);
            policy.ThrowOnDestroyIds = new HashSet<int> { 2 };

            Assert.Throws<InvalidOperationException>(() => pool.Clear());

            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(3));
            Assert.That(statsLog.Count, Is.EqualTo(1));
        }

        [Test]
        public void TrimExcess_WhenOnDestroyThrowsOnMultipleItems_DestroysTargetThrowsAggregateAndNotifiesStats()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 8);
            pool.Prewarm(4);
            var statsLog = new List<PoolStats>();
            pool.StatsChanged += s => statsLog.Add(s);
            policy.ThrowOnDestroy = true;

            var ex = Assert.Throws<AggregateException>(() => pool.TrimExcess(1));

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.InnerExceptions.Count, Is.EqualTo(3));
            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(3));
            Assert.That(statsLog.Count, Is.EqualTo(1));
            Assert.That(statsLog[0].CountInactive, Is.EqualTo(1));
            policy.ThrowOnDestroy = false;
        }

        [Test]
        public void Dispose_WhenOnDestroyThrowsOnMultipleItems_DestroysAllDisposesPolicyAndNotifiesStats()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            pool.Prewarm(3);
            var statsLog = new List<PoolStats>();
            pool.StatsChanged += s => statsLog.Add(s);
            policy.ThrowOnDestroy = true;

            var ex = Assert.Throws<AggregateException>(() => pool.Dispose());

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.InnerExceptions.Count, Is.EqualTo(3));
            Assert.That(pool.IsDisposed, Is.True);
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(3));
            Assert.That(policy.Disposed, Is.True);
            Assert.That(statsLog.Count, Is.EqualTo(1));
        }

        [Test]
        public void RentAndTryRent_WhenCreateThrows_LeaveStatsUnchangedAndDoNotNotify()
        {
            var policy = new RecordingPolicy { ThrowOnCreate = true };
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 4);
            var statsNotifications = 0;
            var rentedNotifications = 0;
            pool.StatsChanged += _ => statsNotifications++;
            pool.Rented += _ => rentedNotifications++;

            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.Throws<InvalidOperationException>(() => pool.TryRent(out _));

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalCreated, Is.EqualTo(0));
            Assert.That(pool.TotalRented, Is.EqualTo(0));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(0));
            Assert.That(statsNotifications, Is.EqualTo(0));
            Assert.That(rentedNotifications, Is.EqualTo(0));
        }

        [Test]
        public void ScopedRent_Func_AutomaticallyReturnsOnException()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            Assert.Throws<InvalidOperationException>(() =>
                pool.Rent((Func<Item, int>)(_ => throw new InvalidOperationException("func boom")))
            );

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(pool.TotalRented, Is.EqualTo(1));
        }

        [Test]
        public void ScopedRent_WithStateOverloads_PassStateAndReturnEvenOnException()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            var captured = new List<int>();
            pool.Rent((captured, 10), static (item, state) => state.captured.Add(item.Id + state.Item2));

            Assert.That(captured.Count, Is.EqualTo(1));
            Assert.That(captured[0], Is.EqualTo(11));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            var computed = pool.Rent(41, static (item, offset) => item.Id + offset);
            Assert.That(computed, Is.EqualTo(42));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            Assert.Throws<InvalidOperationException>(() =>
                pool.Rent(
                    99,
                    (Action<Item, int>)(static (_, _) => throw new InvalidOperationException("state action boom"))
                )
            );
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            Assert.Throws<InvalidOperationException>(() =>
                pool.Rent(
                    99,
                    (Func<Item, int, int>)(static (_, _) => throw new InvalidOperationException("state func boom"))
                )
            );
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            Assert.Throws<ArgumentNullException>(() => pool.Rent(1, (Action<Item, int>)null!));
            Assert.Throws<ArgumentNullException>(() => pool.Rent(1, (Func<Item, int, int>)null!));
        }

        [Test]
        public void ScopedRent_AllOverloads_AfterDispose_ThrowObjectDisposedException()
        {
            var pool = ObjectPool.Create<Item>().Build();
            pool.Dispose();

            Assert.Throws<ObjectDisposedException>(() => pool.Rent(static _ => { }));
            Assert.Throws<ObjectDisposedException>(() => pool.Rent(static item => item.Id));
            Assert.Throws<ObjectDisposedException>(() => pool.Rent(1, static (_, _) => { }));
            Assert.Throws<ObjectDisposedException>(() => pool.Rent(1, static (item, delta) => item.Id + delta));
        }

        [Test]
        public void ObjectPoolBuilder_InvalidArguments_Throw()
        {
            Assert.Throws<ArgumentNullException>(() => ObjectPool.Create((IPooledObjectPolicy<Item>)null!));
            Assert.Throws<ArgumentNullException>(() => ObjectPool.Create((Func<Item>)null!));

            var builder = ObjectPool.Create<Item>();
            Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithMaxCapacity(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithMaxActive(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithPrewarm(-1));
            Assert.Throws<ArgumentNullException>(() => builder.OnRent(null!));
            Assert.Throws<ArgumentNullException>(() => builder.OnReturn(null!));
            Assert.Throws<ArgumentNullException>(() => builder.OnDestroy(null!));
        }

        [Test]
        public void ObjectPoolBuilder_Build_WhenPrewarmThrows_DisposesPoolAndInnerPolicy()
        {
            var policy = new RecordingPolicy { ThrowOnCreateCallNumber = 2 };

            Assert.Throws<InvalidOperationException>(() => ObjectPool.Create(policy).WithPrewarm(3).Build());

            Assert.That(policy.Disposed, Is.True);
            Assert.That(policy.Calls, Contains.Item("Create:1"));
            Assert.That(policy.Calls, Contains.Item("OnDestroy:1"));
        }

        [Test]
        public void ObjectPoolBuilder_MultipleCallbacksAndCallbackWrappingPolicy_InvokeInExpectedOrder()
        {
            var policy = new RecordingPolicy();
            var pool = ObjectPool
                .Create(policy)
                .OnRent(item => policy.Calls.Add($"ExtraRent1:{item.Id}"))
                .OnRent(item => policy.Calls.Add($"ExtraRent2:{item.Id}"))
                .OnReturn(item => policy.Calls.Add($"ExtraReturn1:{item.Id}"))
                .OnReturn(item => policy.Calls.Add($"ExtraReturn2:{item.Id}"))
                .OnDestroy(item => policy.Calls.Add($"ExtraDestroy1:{item.Id}"))
                .OnDestroy(item => policy.Calls.Add($"ExtraDestroy2:{item.Id}"))
                .Build();

            var handle = pool.Rent();
            handle.Return();
            pool.Dispose();

            Assert.That(policy.Calls, Is.EqualTo(_callbackWrappingOrder));
            Assert.That(policy.Disposed, Is.True);
        }

        [Test]
        public void CallbackWrappingPolicy_WhenExtraOnDestroyThrows_StillCallsInnerOnDestroy()
        {
            var policy = new RecordingPolicy();
            var pool = ObjectPool
                .Create(policy)
                .OnDestroy(item =>
                {
                    policy.Calls.Add($"ExtraDestroy:{item.Id}");
                    throw new InvalidOperationException("extra destroy failed");
                })
                .Build();

            pool.Prewarm(1);
            policy.Calls.Clear();

            Assert.Throws<InvalidOperationException>(() => pool.Dispose());

            Assert.That(policy.Calls, Is.EqualTo(_callbackWrappingDestroyExceptionOrder));
            Assert.That(policy.Disposed, Is.True);
        }

        [Test]
        public void MaxCapacityZero_NeverCachesReturnedItemsAndPrewarmDoesNothing()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 0);
            var statsNotifications = 0;
            pool.StatsChanged += _ => statsNotifications++;

            pool.Prewarm(5);

            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalCreated, Is.EqualTo(0));
            Assert.That(statsNotifications, Is.EqualTo(0));

            var handle = pool.Rent();
            handle.Return();

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
            Assert.That(pool.TotalCreated, Is.EqualTo(1));
            Assert.That(pool.TotalDestroyed, Is.EqualTo(1));
            Assert.That(policy.Calls, Is.EqualTo(_destroyedCalls));
        }

        [Test]
        public void NoOpOperations_DoNotFireStatsChanged()
        {
            var pool = new ObjectPool<Item>(new RecordingPolicy(), maxCapacity: 4);
            pool.Prewarm(2);
            var statsNotifications = 0;
            pool.StatsChanged += _ => statsNotifications++;

            pool.Prewarm(0);
            pool.Prewarm(2);
            pool.TrimExcess(2);
            pool.TrimExcess(10);

            Assert.That(statsNotifications, Is.EqualTo(0));

            pool.Clear();
            statsNotifications = 0;

            pool.Clear();
            pool.TrimExcess(0);
            pool.Dispose();

            Assert.That(statsNotifications, Is.EqualTo(0));
        }

        [Test]
        public void PoolStats_AllFieldEquality_ToString_AndPeakActiveNonDecreasing()
        {
            var baseline = new PoolStats(1, 2, 10, 20, 3, 4, 5, 6);

            Assert.That(baseline.Equals(null), Is.False);
            Assert.That(baseline.Equals("other"), Is.False);
            Assert.That(baseline != new PoolStats(9, 2, 10, 20, 3, 4, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 9, 10, 20, 3, 4, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 99, 20, 3, 4, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 10, 99, 3, 4, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 10, 20, 9, 4, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 10, 20, 3, 9, 5, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 10, 20, 3, 4, 9, 6), Is.True);
            Assert.That(baseline != new PoolStats(1, 2, 10, 20, 3, 4, 5, 9), Is.True);
            Assert.That(baseline.ToString(), Is.EqualTo("Active=1, Inactive=2, MaxCapacity=10, PeakActive=3"));

            using var pool = ObjectPool.Create<Item>().Build();
            var h1 = pool.Rent();
            var h2 = pool.Rent();
            var h3 = pool.Rent();
            Assert.That(pool.PeakActive, Is.EqualTo(3));

            h1.Return();
            h2.Return();
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.PeakActive, Is.EqualTo(3));

            var h4 = pool.Rent();
            Assert.That(pool.CountActive, Is.EqualTo(2));
            Assert.That(pool.PeakActive, Is.EqualTo(3));

            h3.Return();
            h4.Return();
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.PeakActive, Is.EqualTo(3));
        }
    }
}
