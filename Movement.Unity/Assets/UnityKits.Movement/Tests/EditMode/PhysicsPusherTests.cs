using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class PhysicsPusherTests
    {
        [Test]
        public void DeltaVelocity_SameMass_Halves()
        {
            var delta = PhysicsPusher.DeltaVelocityForPush(new Vector3(4f, 0f, 0f), 1f, 1f);
            Assert.That(delta.x, Is.EqualTo(2f).Within(0.001f));
            Assert.That(delta.y, Is.EqualTo(0f));
            Assert.That(delta.z, Is.EqualTo(0f));
        }

        [Test]
        public void DeltaVelocity_HeavyTarget_GetsMassRatioShare()
        {
            var delta = PhysicsPusher.DeltaVelocityForPush(new Vector3(4f, 0f, 0f), 1f, 3f);
            Assert.That(delta.x, Is.EqualTo(1f).Within(0.001f));
        }

        [Test]
        public void DeltaVelocity_LightTarget_GetsMost()
        {
            var delta = PhysicsPusher.DeltaVelocityForPush(new Vector3(4f, 0f, 0f), 3f, 1f);
            Assert.That(delta.x, Is.EqualTo(3f).Within(0.001f));
        }

        [Test]
        public void DeltaVelocity_VerticalComponent_IsDropped()
        {
            var delta = PhysicsPusher.DeltaVelocityForPush(new Vector3(3f, 5f, 0f), 1f, 1f);
            Assert.That(delta.x, Is.EqualTo(1.5f).Within(0.001f));
            Assert.That(delta.y, Is.EqualTo(0f));
        }

        [Test]
        public void DeltaVelocity_ZeroVelocity_ReturnsZero()
        {
            var delta = PhysicsPusher.DeltaVelocityForPush(Vector3.zero, 1f, 1f);
            Assert.That(delta, Is.EqualTo(Vector3.zero));
        }
    }
}
