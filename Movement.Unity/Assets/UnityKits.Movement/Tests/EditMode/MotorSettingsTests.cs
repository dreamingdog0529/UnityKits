using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class MotorSettingsTests
    {
        [Test]
        public void Defaults_MatchTunedValues()
        {
            var settings = new MotorSettings();

            Assert.That(settings.Radius, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(settings.Height, Is.EqualTo(2.0f).Within(0.0001f));
            Assert.That(settings.Gravity, Is.EqualTo(-9.81f).Within(0.0001f));
            Assert.That(settings.MaxFallSpeed, Is.EqualTo(40f).Within(0.0001f));
            Assert.That(settings.RotationRateDegrees, Is.EqualTo(540f).Within(0.0001f));
            Assert.That(settings.SlopeLimitDegrees, Is.EqualTo(50f).Within(0.0001f));
            Assert.That(settings.StepOffset, Is.EqualTo(0.45f).Within(0.0001f));
            Assert.That(settings.PerchOffset, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(settings.PerchAdditionalHeight, Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(settings.Mass, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(settings.CollisionLayers.value, Is.EqualTo(1));

            Assert.That(settings.Locomotion, Is.Not.Null);
            Assert.That(settings.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(0.0001f));
            Assert.That(settings.Locomotion.Acceleration, Is.EqualTo(20f).Within(0.0001f));
            Assert.That(settings.Locomotion.GroundFriction, Is.EqualTo(8f).Within(0.0001f));
            Assert.That(settings.Locomotion.BrakingDeceleration, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(settings.Locomotion.AirControl, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(settings.Locomotion.AirFriction, Is.EqualTo(0f).Within(0.0001f));

            Assert.That(settings.Jump, Is.Not.Null);
            Assert.That(settings.Jump.JumpImpulse, Is.EqualTo(6.5f).Within(0.0001f));
            Assert.That(settings.Jump.MaxJumps, Is.EqualTo(2));
            Assert.That(settings.Jump.JumpReleaseVelocityScale, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(settings.Jump.CoyoteTime, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(settings.Jump.JumpBufferTime, Is.EqualTo(0f).Within(0.0001f));

            Assert.That(settings.Crouch, Is.Not.Null);
            Assert.That(settings.Crouch.CrouchHeight, Is.EqualTo(1.25f).Within(0.0001f));
            Assert.That(settings.Crouch.CrouchSpeed, Is.EqualTo(3f).Within(0.0001f));
        }
    }
}
