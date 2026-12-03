using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.Profiling;

namespace UnityKits.Movement.Tests
{
    public sealed class MotorAbilitySetTests
    {
        private sealed class TestAbility : MovementAbility { }

        [Test]
        public void Snapshot_WithoutMembershipChange_ReturnsSameArray()
        {
            var set = new MotorAbilitySet();
            set.Add(new TestAbility());

            var first = set.Snapshot();
            var second = set.Snapshot();

            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void Snapshot_AfterMembershipChange_ReflectsChangeAndKeepsPreviousArray()
        {
            var set = new MotorAbilitySet();
            var first = new TestAbility();
            set.Add(first);
            var before = set.Snapshot();

            var second = new TestAbility();
            set.Add(second);
            var afterAdd = set.Snapshot();

            Assert.That(afterAdd, Is.Not.SameAs(before));
            Assert.That(afterAdd.Length, Is.EqualTo(2));
            Assert.That(before.Length, Is.EqualTo(1));
            Assert.That(before[0], Is.SameAs(first));

            set.Remove(first);
            var afterRemove = set.Snapshot();
            Assert.That(afterRemove.Length, Is.EqualTo(1));
            Assert.That(afterRemove[0], Is.SameAs(second));
        }

        [Test]
        public void Snapshot_WithoutMembershipChange_DoesNotAllocatePerCall()
        {
            var set = new MotorAbilitySet();
            set.Add(new TestAbility());
            set.Add(new TestAbility());
            set.Add(new TestAbility());
            set.Snapshot();

            const int iterations = 20000;
            var retained = new List<MovementAbility[]>(iterations);
            System.GC.Collect();
            var beforeBytes = Profiler.GetMonoUsedSizeLong();
            for (var i = 0; i < iterations; i++)
            {
                retained.Add(set.Snapshot());
            }

            var allocatedPerCall = (double)(Profiler.GetMonoUsedSizeLong() - beforeBytes) / iterations;
            Assert.That(retained.Count, Is.EqualTo(iterations));
            Assert.That(allocatedPerCall, Is.LessThan(5.0), $"allocated per call: {allocatedPerCall:F2} bytes");
        }
    }
}
