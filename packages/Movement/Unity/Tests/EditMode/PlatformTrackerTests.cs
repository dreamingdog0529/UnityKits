using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class PlatformTrackerTests
    {
        [Test]
        public void ComputeCarry_Translation_MovesCharacterAndComputesVelocity()
        {
            var settings = new PlatformSettings();
            var carried = PlatformTracker.ComputeCarry(
                new Vector3(1f, 2f, 0f),
                Vector3.zero,
                Quaternion.identity,
                new Vector3(2f, 0f, 0f),
                Quaternion.identity,
                0.5f,
                settings,
                out var yawDelta,
                out var pointVelocity
            );

            Assert.That(carried.x, Is.EqualTo(3f).Within(0.001f));
            Assert.That(carried.y, Is.EqualTo(2f).Within(0.001f));
            Assert.That(yawDelta, Is.EqualTo(0f).Within(0.001f));
            Assert.That(pointVelocity.x, Is.EqualTo(4f).Within(0.01f));
        }

        [Test]
        public void ComputeCarry_Rotation_OrbitsAnchorAndTracksYaw()
        {
            var settings = new PlatformSettings();
            var carried = PlatformTracker.ComputeCarry(
                new Vector3(2f, 1f, 0f),
                Vector3.zero,
                Quaternion.identity,
                Vector3.zero,
                Quaternion.Euler(0f, 90f, 0f),
                1f,
                settings,
                out var yawDelta,
                out var pointVelocity
            );

            Assert.That(carried.x, Is.EqualTo(0f).Within(0.001f));
            Assert.That(carried.z, Is.EqualTo(-2f).Within(0.001f));
            Assert.That(yawDelta, Is.EqualTo(90f).Within(0.01f));
            Assert.That(pointVelocity.magnitude, Is.GreaterThan(0.1f));
        }

        [Test]
        public void ComputeCarry_FlagsDisabled_SuppressMovementAndRotation()
        {
            var settings = new PlatformSettings { FollowMovement = false, FollowRotation = false };
            var start = new Vector3(2f, 1f, 0f);
            var carried = PlatformTracker.ComputeCarry(
                start,
                Vector3.zero,
                Quaternion.identity,
                new Vector3(3f, 0f, 0f),
                Quaternion.Euler(0f, 90f, 0f),
                1f,
                settings,
                out var yawDelta,
                out _
            );

            Assert.That(carried, Is.EqualTo(start));
            Assert.That(yawDelta, Is.EqualTo(0f).Within(0.001f));
        }
    }
}
