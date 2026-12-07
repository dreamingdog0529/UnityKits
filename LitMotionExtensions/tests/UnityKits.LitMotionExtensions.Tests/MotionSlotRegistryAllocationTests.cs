using System;
using NUnit.Framework;

namespace UnityKits.LitMotionExtensions.Tests
{
    public class MotionSlotRegistryAllocationTests
    {
        [Test]
        public void ClaimReplacementAfterWarmupAllocatesNothing()
        {
            var engine = new FakeMotionEngine();
            var registry = MotionSlotRegistry
                .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(engine))
                .Build();

            // 初回登録と初回置換をウォームアップして型初期化・JIT の影響を除く
            FakeHandle warmup1 = engine.Start();
            FakeHandle warmup2 = engine.Start();
            FakeHandle next = engine.Start();
            registry.Claim(1, MotionProperty.Position, warmup1);
            registry.Claim(1, MotionProperty.Position, warmup2);

            long before = GC.GetAllocatedBytesForCurrentThread();
            registry.Claim(1, MotionProperty.Position, next);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(allocated, Is.EqualTo(0));
        }

        [Test]
        public void TryGetAndIsActiveAfterWarmupAllocateNothing()
        {
            var engine = new FakeMotionEngine();
            var registry = MotionSlotRegistry
                .Create<int, FakeHandle, FakeHandleAdapter>(new FakeHandleAdapter(engine))
                .Build();

            FakeHandle handle = engine.Start();
            registry.Claim(1, MotionProperty.Position, handle);
            registry.TryGet(1, MotionProperty.Position, out _);
            _ = registry.IsActive(1, MotionProperty.Position);

            long before = GC.GetAllocatedBytesForCurrentThread();
            bool found = registry.TryGet(1, MotionProperty.Position, out FakeHandle current);
            bool active = registry.IsActive(1, MotionProperty.Position);
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.That(found, Is.True);
            Assert.That(active, Is.True);
            Assert.That(current, Is.EqualTo(handle));
            Assert.That(allocated, Is.EqualTo(0));
        }
    }
}
