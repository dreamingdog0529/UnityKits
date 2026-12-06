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
            Assert.That(settings.Mass, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(settings.CollisionLayers.value, Is.EqualTo(1));
            Assert.That(settings.Interpolation, Is.EqualTo(RigidbodyInterpolation.None));

            Assert.That(settings.Locomotion, Is.Not.Null);
            Assert.That(settings.Locomotion.MaxSpeed, Is.EqualTo(5f).Within(0.0001f));
            Assert.That(settings.Locomotion.Acceleration, Is.EqualTo(20f).Within(0.0001f));
            Assert.That(settings.Locomotion.GroundFriction, Is.EqualTo(8f).Within(0.0001f));
            Assert.That(settings.Locomotion.BrakingDeceleration, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(settings.Locomotion.AirControl, Is.EqualTo(0.3f).Within(0.0001f));
            Assert.That(settings.Locomotion.AirFriction, Is.EqualTo(0f).Within(0.0001f));

            Assert.That(settings.Jump, Is.Not.Null);
            Assert.That(settings.Jump.Impulse, Is.EqualTo(6.5f).Within(0.0001f));
            Assert.That(settings.Jump.MaxJumps, Is.EqualTo(2));
            Assert.That(settings.Jump.ReleaseVelocityScale, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(settings.Jump.CoyoteTime, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(settings.Jump.BufferTime, Is.EqualTo(0f).Within(0.0001f));

            Assert.That(settings.Crouch, Is.Not.Null);
            Assert.That(settings.Crouch.Enabled, Is.True);
            Assert.That(settings.Crouch.Height, Is.EqualTo(1.25f).Within(0.0001f));
            Assert.That(settings.Crouch.MaxSpeed, Is.EqualTo(3f).Within(0.0001f));

            Assert.That(settings.Grounding, Is.Not.Null);
            Assert.That(settings.Grounding.SnapDistance, Is.EqualTo(0.45f).Within(0.0001f));
            Assert.That(settings.Grounding.PerchOffset, Is.EqualTo(0.5f).Within(0.0001f));
            Assert.That(settings.Grounding.PerchAdditionalHeight, Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(settings.Grounding.MaxDownwardSlopeChangeDegrees, Is.EqualTo(50f).Within(0.0001f));
            Assert.That(settings.Grounding.CancelGroundingWhenMovingOffLedge, Is.True);
            Assert.That(settings.Grounding.UseFlatBaseForGroundCheck, Is.False);

            Assert.That(settings.Step, Is.Not.Null);
            Assert.That(settings.Step.MaxStepHeight, Is.EqualTo(0.45f).Within(0.0001f));
            Assert.That(settings.Step.ExtraStepCheckDistance, Is.EqualTo(0.15f).Within(0.0001f));
            Assert.That(settings.Step.StepGroundingRadiusScale, Is.EqualTo(0.75f).Within(0.0001f));

            Assert.That(settings.Platform, Is.Not.Null);
            Assert.That(settings.Platform.FollowMovement, Is.True);
            Assert.That(settings.Platform.FollowRotation, Is.True);
            Assert.That(settings.Platform.InheritVelocityOnLeave, Is.True);
        }

        [Test]
        public void Setters_ClampInvalidValues()
        {
            var settings = new MotorSettings();

            settings.Radius = 0f;
            Assert.That(settings.Radius, Is.GreaterThan(0f));

            settings.Radius = 1.5f;
            Assert.That(settings.Height, Is.GreaterThanOrEqualTo(settings.Radius * 2f));

            settings.Height = 0.1f;
            Assert.That(settings.Height, Is.EqualTo(settings.Radius * 2f).Within(0.0001f));

            settings.Mass = -5f;
            Assert.That(settings.Mass, Is.GreaterThan(0f));

            settings.SlopeLimitDegrees = 120f;
            Assert.That(settings.SlopeLimitDegrees, Is.EqualTo(90f));
            settings.SlopeLimitDegrees = -10f;
            Assert.That(settings.SlopeLimitDegrees, Is.EqualTo(0f));

            settings.Gravity = 5f;
            Assert.That(settings.Gravity, Is.EqualTo(0f));

            settings.MaxFallSpeed = -10f;
            Assert.That(settings.MaxFallSpeed, Is.EqualTo(0f));

            settings.Locomotion.AirControl = 2f;
            Assert.That(settings.Locomotion.AirControl, Is.EqualTo(1f));
            settings.Locomotion.MaxSpeed = float.NaN;
            Assert.That(float.IsNaN(settings.Locomotion.MaxSpeed), Is.False);

            settings.Jump.MaxJumps = -3;
            Assert.That(settings.Jump.MaxJumps, Is.EqualTo(0));
            settings.Jump.ReleaseVelocityScale = 3f;
            Assert.That(settings.Jump.ReleaseVelocityScale, Is.EqualTo(1f));

            settings.Grounding.SnapDistance = -1f;
            Assert.That(settings.Grounding.SnapDistance, Is.EqualTo(0f));
            settings.Grounding.PerchOffset = float.NaN;
            Assert.That(settings.Grounding.PerchOffset, Is.EqualTo(0.5f).Within(0.0001f));
            settings.Grounding.PerchAdditionalHeight = -2f;
            Assert.That(settings.Grounding.PerchAdditionalHeight, Is.EqualTo(0f));
            settings.Grounding.MaxDownwardSlopeChangeDegrees = 120f;
            Assert.That(settings.Grounding.MaxDownwardSlopeChangeDegrees, Is.EqualTo(90f));
            settings.Grounding.MaxDownwardSlopeChangeDegrees = -5f;
            Assert.That(settings.Grounding.MaxDownwardSlopeChangeDegrees, Is.EqualTo(0f));

            settings.Step.MaxStepHeight = -1f;
            Assert.That(settings.Step.MaxStepHeight, Is.EqualTo(0f));
            settings.Step.ExtraStepCheckDistance = -0.5f;
            Assert.That(settings.Step.ExtraStepCheckDistance, Is.EqualTo(0f));
            settings.Step.StepGroundingRadiusScale = 0f;
            Assert.That(settings.Step.StepGroundingRadiusScale, Is.EqualTo(0.1f).Within(0.0001f));
            settings.Step.StepGroundingRadiusScale = 2f;
            Assert.That(settings.Step.StepGroundingRadiusScale, Is.EqualTo(1f).Within(0.0001f));

            settings.Crouch.Height = 0.1f;
            settings.Validate();
            Assert.That(settings.Crouch.Height, Is.EqualTo(settings.Radius * 2f).Within(0.0001f));
        }

        [Test]
        public void Validate_ClampsPerchOffsetToRadiusAndSanitizesNonFiniteValues()
        {
            var settings = new MotorSettings();
            settings.Radius = 0.35f;
            settings.Grounding.PerchOffset = 1.2f;
            settings.Grounding.SnapDistance = float.PositiveInfinity;
            settings.Grounding.PerchAdditionalHeight = float.NegativeInfinity;
            settings.Grounding.MaxDownwardSlopeChangeDegrees = float.NaN;
            settings.Step.MaxStepHeight = float.NaN;
            settings.Step.ExtraStepCheckDistance = float.PositiveInfinity;
            settings.Step.StepGroundingRadiusScale = float.NegativeInfinity;

            settings.Validate();

            Assert.That(settings.Grounding.PerchOffset, Is.EqualTo(0.35f).Within(0.0001f));
            Assert.That(settings.Grounding.SnapDistance, Is.EqualTo(0.45f).Within(0.0001f));
            Assert.That(settings.Grounding.PerchAdditionalHeight, Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(settings.Grounding.MaxDownwardSlopeChangeDegrees, Is.EqualTo(50f).Within(0.0001f));
            Assert.That(settings.Step.MaxStepHeight, Is.EqualTo(0.45f).Within(0.0001f));
            Assert.That(settings.Step.ExtraStepCheckDistance, Is.EqualTo(0.15f).Within(0.0001f));
            Assert.That(settings.Step.StepGroundingRadiusScale, Is.EqualTo(0.75f).Within(0.0001f));

            settings.Grounding.PerchOffset = -0.5f;
            settings.Validate();
            Assert.That(settings.Grounding.PerchOffset, Is.EqualTo(0f).Within(0.0001f));

            settings.Grounding.PerchOffset = float.NaN;
            settings.Validate();
            Assert.That(settings.Grounding.PerchOffset, Is.EqualTo(0.35f).Within(0.0001f));
        }

        [Test]
        public void SlopeLimitOverride_ClampsToZeroNinety()
        {
            var obj = new GameObject("SlopeOverrideTest");
            try
            {
                var over = obj.AddComponent<SlopeLimitOverride>();
                over.SlopeLimitDegrees = 120f;
                Assert.That(over.SlopeLimitDegrees, Is.EqualTo(90f));

                over.SlopeLimitDegrees = -15f;
                Assert.That(over.SlopeLimitDegrees, Is.EqualTo(0f));

                over.SlopeLimitDegrees = float.NaN;
                Assert.That(over.SlopeLimitDegrees, Is.EqualTo(50f));
            }
            finally
            {
                Object.DestroyImmediate(obj);
            }
        }
    }
}
