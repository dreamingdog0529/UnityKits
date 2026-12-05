using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Pooling.Tests
{
    public sealed class ObjectPoolTests
    {
        private static readonly string[] _prewarmCalls = { "Create:1", "Create:2" };
        private static readonly string[] _overflowCalls = { "Create:1", "OnRent:1", "Create:2", "OnRent:2", "OnReturn:1", "OnReturn:2", "OnDestroy:2" };
        private static readonly string[] _createAndRentCalls = { "Create:1", "OnRent:1" };
        private static readonly string[] _createAndRentTwiceCalls = { "Create:1", "OnRent:1", "OnReturn:1", "OnRent:1" };
        private static readonly string[] _returnedCalls = { "Create:1", "OnRent:1", "OnReturn:1" };
        private static readonly string[] _destroyedCalls = { "Create:1", "OnRent:1", "OnReturn:1", "OnDestroy:1" };
        private static readonly string[] _rentFailureCalls = { "Create:1", "OnRent:1", "OnDestroy:1" };
        private static readonly Type[] _exportedTypes = { typeof(IPooledObjectPolicy<>), typeof(ObjectPool<>), typeof(PooledHandle<>) };

        private sealed class Item
        {
            public Item(int id)
            {
                Id = id;
            }

            public int Id { get; }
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
                    throw new InvalidOperationException("OnRent failed (injected).");
            }

            public void OnReturn(Item item)
            {
                Calls.Add($"OnReturn:{item.Id}");
                if (ThrowOnReturn)
                    throw new InvalidOperationException("OnReturn failed (injected).");
            }

            public void OnDestroy(Item item)
            {
                Calls.Add($"OnDestroy:{item.Id}");
                if (ThrowOnDestroy)
                    throw new InvalidOperationException("OnDestroy failed (injected).");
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
        public void PublicSurface_ExportsOnlyTheThreeCoreTypes()
        {
            var exported = typeof(ObjectPool<>).Assembly.GetExportedTypes();

            Assert.That(exported, Is.EquivalentTo(_exportedTypes));
        }

        [Test]
        public void Constructor_NullPolicy_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => _ = new ObjectPool<Item>(null!));
        }

        [Test]
        public void Constructor_NegativeMaxCapacity_ThrowsArgumentOutOfRangeException()
        {
            var policy = new RecordingPolicy();

            Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ObjectPool<Item>(policy, -1));
        }

        [Test]
        public void Rent_OnEmptyPool_CallsCreateThenOnRent()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy);

            using var handle = pool.Rent();

            Assert.That(policy.Calls, Is.EqualTo(_createAndRentCalls));
            Assert.That(handle.IsValid, Is.True);
            Assert.That(handle.Value.Id, Is.EqualTo(1));
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
        }

        [Test]
        public void Rent_WhenCreateReturnsNull_ThrowsInvalidOperationExceptionAndDoesNotCountActive()
        {
            using var pool = new ObjectPool<Item>(new NullCreatePolicy());

            Assert.Throws<InvalidOperationException>(() => pool.Rent());
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(0));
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
        public void Return_WhenCapacityIsFull_CallsOnReturnThenOnDestroy()
        {
            var policy = new RecordingPolicy();
            using var pool = new ObjectPool<Item>(policy, maxCapacity: 1);

            var first = pool.Rent();
            var second = pool.Rent();
            first.Dispose();
            second.Dispose();

            Assert.That(pool.CountInactive, Is.EqualTo(1));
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
        public void RentPrewarmAndClear_AfterDispose_ThrowObjectDisposedException()
        {
            var policy = new RecordingPolicy();
            var pool = new ObjectPool<Item>(policy);
            pool.Dispose();

            Assert.Throws<ObjectDisposedException>(() => pool.Rent());
            Assert.Throws<ObjectDisposedException>(() => pool.Prewarm(1));
            Assert.Throws<ObjectDisposedException>(() => pool.Clear());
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
    }
}
