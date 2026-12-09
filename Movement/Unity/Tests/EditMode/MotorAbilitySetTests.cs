using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.Movement.Tests
{
    public sealed class MotorAbilitySetTests
    {
        private sealed class TestAbility : MovementAbility
        {
            private readonly int? _priority;

            public TestAbility(int? priority = null)
            {
                _priority = priority;
            }

            public override int? VelocityPriority => _priority;
        }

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
            var beforeBytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations; i++)
            {
                retained.Add(set.Snapshot());
            }

            var afterBytes = GC.GetAllocatedBytesForCurrentThread();
            var allocatedPerCall = (double)(afterBytes - beforeBytes) / iterations;
            Assert.That(retained.Count, Is.EqualTo(iterations));
            Assert.That(allocatedPerCall, Is.LessThan(1.0), $"allocated per call: {allocatedPerCall:F4} bytes");
        }

        [Test]
        public void ResolveVelocityOwner_NullPriorities_ReturnsNull()
        {
            var set = new MotorAbilitySet();
            set.Add(new TestAbility(null));
            set.Add(new TestAbility(null));

            Assert.That(set.ResolveVelocityOwner(), Is.Null);
        }

        [Test]
        public void ResolveVelocityOwner_HigherPriorityWins()
        {
            var set = new MotorAbilitySet();
            var low = new TestAbility(3);
            var high = new TestAbility(10);
            set.Add(low);
            set.Add(high);

            Assert.That(set.ResolveVelocityOwner(), Is.SameAs(high));
        }

        [Test]
        public void ResolveVelocityOwner_EqualPriority_EarliestRegisteredWins()
        {
            var set = new MotorAbilitySet();
            var first = new TestAbility(5);
            var second = new TestAbility(5);
            set.Add(first);
            set.Add(second);

            Assert.That(set.ResolveVelocityOwner(), Is.SameAs(first));
        }

        [Test]
        public void ResolveVelocityOwner_MinValuePriority_StillClaimsOwnership()
        {
            var set = new MotorAbilitySet();
            var min = new TestAbility(int.MinValue);
            set.Add(min);

            Assert.That(set.ResolveVelocityOwner(), Is.SameAs(min));
        }

        [Test]
        public void ResolveVelocityOwner_SkipsDisabledAbility()
        {
            var set = new MotorAbilitySet();
            var high = new TestAbility(10) { IsEnabled = false };
            var low = new TestAbility(1);
            set.Add(high);
            set.Add(low);

            Assert.That(set.ResolveVelocityOwner(), Is.SameAs(low));
        }
    }
}
