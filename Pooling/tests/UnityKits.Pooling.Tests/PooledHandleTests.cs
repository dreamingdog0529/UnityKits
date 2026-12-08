using System;
using NUnit.Framework;

namespace UnityKits.Pooling.Tests
{
    public sealed class PooledHandleTests
    {
        private sealed class Item { }

        private sealed class SimplePolicy : IPooledObjectPolicy<Item>
        {
            public Item Create() => new();

            public void OnRent(Item item) { }

            public void OnReturn(Item item) { }

            public void OnDestroy(Item item) { }
        }

        [Test]
        public void Handle_AfterReturn_ValueThrowsAndTryGetValueFails()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy());

            var handle = pool.Rent();
            handle.Return();

            Assert.That(handle.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() => _ = handle.Value);
            Assert.That(handle.TryGetValue(out var value), Is.False);
            Assert.That(value, Is.Null);
        }

        [Test]
        public void DefaultHandle_IsInvalidAndDisposeIsNoOp()
        {
            var handle = default(PooledHandle<Item>);

            Assert.That(handle.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() => _ = handle.Value);
            Assert.That(handle.TryGetValue(out _), Is.False);
            Assert.DoesNotThrow(() => handle.Dispose());
        }

        [Test]
        public void StaleHandle_AfterSlotIsRentedAgain_DoesNotReturnTheNewRental()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy());

            var stale = pool.Rent();
            stale.Dispose();

            var current = pool.Rent();
            stale.Dispose();

            Assert.That(current.IsValid, Is.True);
            Assert.That(stale != current, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(1));
            Assert.That(pool.CountInactive, Is.EqualTo(0));

            current.Dispose();
            Assert.That(pool.CountInactive, Is.EqualTo(1));
        }

        [Test]
        public void Handle_Equality_ComparesSlotAndGeneration()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy());

            var first = pool.Rent();
            var copy = first;
            var second = pool.Rent();

            Assert.That(first == copy, Is.True);
            Assert.That(first.Equals((object)copy), Is.True);
            Assert.That(first.GetHashCode(), Is.EqualTo(copy.GetHashCode()));
            Assert.That(first != second, Is.True);

            first.Dispose();
            second.Dispose();
        }

        [Test]
        public void Generation_WrapsAroundSkippingZero()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy());
            var slot = new PoolSlot<Item>(pool, new Item(), uint.MaxValue);

            slot.AdvanceGeneration();

            Assert.That(slot.Generation, Is.EqualTo(PoolSlot<Item>.InitialGeneration));
        }

        [Test]
        public void GenerationWrapAround_ThroughPoolReturnAndRent_InvalidatesPreviousHandleAndSkipsZero()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy(), maxCapacity: 4);
            var activePlaceholder = pool.Rent();
            var wrappedItem = new Item();
            var slot = new PoolSlot<Item>(pool, wrappedItem, uint.MaxValue);
            var stale = new PooledHandle<Item>(slot, uint.MaxValue);

            Assert.That(stale.IsValid, Is.True);

            stale.Return();

            Assert.That(stale.IsValid, Is.False);
            Assert.That(stale.TryGetValue(out _), Is.False);
            Assert.That(slot.Generation, Is.EqualTo(PoolSlot<Item>.InitialGeneration));
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));

            var reRented = pool.Rent();
            Assert.That(reRented.IsValid, Is.True);
            Assert.That(reRented.Value, Is.SameAs(wrappedItem));
            Assert.That(stale != reRented, Is.True);

            stale.Return();
            Assert.That(reRented.IsValid, Is.True);
            Assert.That(pool.CountActive, Is.EqualTo(1));

            reRented.Return();
            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));
            Assert.That(activePlaceholder.IsValid, Is.True);
        }

        [Test]
        public void CopiedHandle_ReturningOriginalInvalidatesCopyAndSecondReturnIsNoOp()
        {
            using var pool = new ObjectPool<Item>(new SimplePolicy());

            var original = pool.Rent();
            var copy = original;

            original.Return();

            Assert.That(original.IsValid, Is.False);
            Assert.That(copy.IsValid, Is.False);
            Assert.Throws<ObjectDisposedException>(() => _ = copy.Value);

            copy.Return();
            copy.Dispose();

            Assert.That(pool.CountActive, Is.EqualTo(0));
            Assert.That(pool.CountInactive, Is.EqualTo(1));
        }

        [Test]
        public void HandlesFromDifferentPools_AreNotEqualAndReturnIndependently()
        {
            using var poolA = new ObjectPool<Item>(new SimplePolicy());
            using var poolB = new ObjectPool<Item>(new SimplePolicy());

            var handleA = poolA.Rent();
            var handleB = poolB.Rent();

            Assert.That(handleA == handleB, Is.False);
            Assert.That(handleA != handleB, Is.True);
            Assert.That(handleA.Equals((object)handleB), Is.False);

            handleA.Return();

            Assert.That(handleA.IsValid, Is.False);
            Assert.That(poolA.CountActive, Is.EqualTo(0));
            Assert.That(poolA.CountInactive, Is.EqualTo(1));
            Assert.That(handleB.IsValid, Is.True);
            Assert.That(poolB.CountActive, Is.EqualTo(1));
            Assert.That(poolB.CountInactive, Is.EqualTo(0));

            handleB.Return();

            Assert.That(poolB.CountActive, Is.EqualTo(0));
            Assert.That(poolB.CountInactive, Is.EqualTo(1));
        }
    }
}
