using System;
using NUnit.Framework;

namespace UnityKits.Input.Core.Tests
{
    public sealed class InputAdjustmentMathTests
    {
        private const float Tolerance = 1e-4f;

        [Test]
        public void ValidateAndClamp_ClampsBoundariesAndPreservesInRange()
        {
            Assert.That(InputAdjustmentMath.ValidateAndClamp(0.5f, 0.1f, 1.0f, "v"), Is.EqualTo(0.5f));
            Assert.That(InputAdjustmentMath.ValidateAndClamp(-2.0f, 0.1f, 1.0f, "v"), Is.EqualTo(0.1f));
            Assert.That(InputAdjustmentMath.ValidateAndClamp(3.5f, 0.1f, 1.0f, "v"), Is.EqualTo(1.0f));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void ValidateAndClamp_NonFinite_ThrowsArgumentOutOfRangeException(float value)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                InputAdjustmentMath.ValidateAndClamp(value, 0f, 1f, nameof(value))
            );
        }

        [Test]
        public void ValidateAndClampDeadzonePair_EnforcesMinGapAndBounds()
        {
            var (inner, outer) = InputAdjustmentMath.ValidateAndClampDeadzonePair(-0.5f, 1.5f, "in", "out");
            Assert.That(inner, Is.EqualTo(InputAdjustmentMath.MinInnerDeadzone));
            Assert.That(outer, Is.EqualTo(InputAdjustmentMath.MaxOuterDeadzone));

            var (inner2, outer2) = InputAdjustmentMath.ValidateAndClampDeadzonePair(0.5f, 0.5f, "in", "out");
            Assert.That(inner2, Is.EqualTo(0.5f));
            Assert.That(outer2, Is.EqualTo(0.5f + InputAdjustmentMath.MinDeadzoneGap).Within(Tolerance));

            var (inner3, outer3) = InputAdjustmentMath.ValidateAndClampDeadzonePair(0.99f, 0.1f, "in", "out");
            Assert.That(inner3, Is.EqualTo(InputAdjustmentMath.MaxInnerDeadzone));
            Assert.That(
                outer3,
                Is.EqualTo(InputAdjustmentMath.MaxInnerDeadzone + InputAdjustmentMath.MinDeadzoneGap).Within(Tolerance)
            );
        }

        [Test]
        public void ApplyStick_Radial_AppliesDeadzoneCurveSensitivityInvertAimAndOuterBoost()
        {
            var inside = InputAdjustmentMath.ApplyStick(
                0.05f,
                0.05f,
                innerDeadzone: 0.1f,
                outerDeadzone: 0.9f,
                DeadzoneShape.Radial,
                responseCurve: 1.0f,
                sensitivityX: 1.0f,
                sensitivityY: 1.0f,
                invertX: false,
                invertY: false,
                aimMultiplier: 1.0f,
                extraBoostFactor: 0.0f,
                outerBoostExtraX: 0.0f,
                outerBoostExtraY: 0.0f
            );
            Assert.That(inside.X, Is.EqualTo(0f));
            Assert.That(inside.Y, Is.EqualTo(0f));

            var half = InputAdjustmentMath.ApplyStick(
                0.5f,
                0.0f,
                innerDeadzone: 0.1f,
                outerDeadzone: 0.9f,
                DeadzoneShape.Radial,
                responseCurve: 2.0f,
                sensitivityX: 2.0f,
                sensitivityY: 1.0f,
                invertX: true,
                invertY: false,
                aimMultiplier: 0.5f,
                extraBoostFactor: 0.5f,
                outerBoostExtraX: 2.0f,
                outerBoostExtraY: 0.0f
            );
            // normalized = (0.5 - 0.1) / 0.8 = 0.5, curved = 0.25, sens = (2.0 + 2.0 * 0.5) * 0.5 = 1.5
            Assert.That(half.X, Is.EqualTo(-0.375f).Within(Tolerance));
            Assert.That(half.Y, Is.EqualTo(0f).Within(Tolerance));

            var saturated = InputAdjustmentMath.ApplyStick(
                0.8f,
                0.8f,
                innerDeadzone: 0.1f,
                outerDeadzone: 0.9f,
                DeadzoneShape.Radial,
                responseCurve: 1.0f,
                sensitivityX: 1.0f,
                sensitivityY: 1.0f,
                invertX: false,
                invertY: true,
                aimMultiplier: 1.0f,
                extraBoostFactor: 0.0f,
                outerBoostExtraX: 0.0f,
                outerBoostExtraY: 0.0f
            );
            var expectedDiag = 1.0f / MathF.Sqrt(2.0f);
            Assert.That(saturated.X, Is.EqualTo(expectedDiag).Within(Tolerance));
            Assert.That(saturated.Y, Is.EqualTo(-expectedDiag).Within(Tolerance));
        }

        [Test]
        public void ApplyStick_Axial_ProcessesEachAxisIndependently()
        {
            var result = InputAdjustmentMath.ApplyStick(
                0.05f,
                -0.5f,
                innerDeadzone: 0.1f,
                outerDeadzone: 0.9f,
                DeadzoneShape.Axial,
                responseCurve: 2.0f,
                sensitivityX: 1.0f,
                sensitivityY: 2.0f,
                invertX: false,
                invertY: false,
                aimMultiplier: 1.0f,
                extraBoostFactor: 0.0f,
                outerBoostExtraX: 0.0f,
                outerBoostExtraY: 0.0f
            );

            Assert.That(result.X, Is.EqualTo(0f));
            Assert.That(result.Y, Is.EqualTo(-0.5f).Within(Tolerance));
        }

        [Test]
        public void ApplyPointer_AppliesSensitivityInvertAndAimMultiplier()
        {
            var result = InputAdjustmentMath.ApplyPointer(
                10.0f,
                -4.0f,
                sensitivityX: 1.5f,
                sensitivityY: 0.5f,
                invertX: true,
                invertY: true,
                aimMultiplier: 0.5f
            );

            Assert.That(result.X, Is.EqualTo(-7.5f).Within(Tolerance));
            Assert.That(result.Y, Is.EqualTo(1.0f).Within(Tolerance));
        }

        [Test]
        public void ApplyTrigger_AppliesClampInvertDeadzoneCurveAndSensitivity()
        {
            Assert.That(InputAdjustmentMath.ApplyTrigger(0.05f, 0.1f, 0.9f, 1.0f, 1.0f, false), Is.EqualTo(0f));
            Assert.That(
                InputAdjustmentMath.ApplyTrigger(0.5f, 0.1f, 0.9f, 2.0f, 2.0f, false),
                Is.EqualTo(0.5f).Within(Tolerance)
            );
            Assert.That(
                InputAdjustmentMath.ApplyTrigger(1.5f, 0.1f, 0.9f, 1.0f, 1.5f, false),
                Is.EqualTo(1.5f).Within(Tolerance)
            );
            Assert.That(
                InputAdjustmentMath.ApplyTrigger(0.0f, 0.1f, 0.9f, 1.0f, 1.0f, invert: true),
                Is.EqualTo(1.0f).Within(Tolerance)
            );
            Assert.That(
                InputAdjustmentMath.ApplyTrigger(1.0f, 0.1f, 0.9f, 1.0f, 1.0f, invert: true),
                Is.EqualTo(0.0f).Within(Tolerance)
            );
        }

        [Test]
        public void IsAtOuterThreshold_HandlesRadialAndAxial()
        {
            Assert.That(InputAdjustmentMath.IsAtOuterThreshold(0.7f, 0.7f, 0.98f, DeadzoneShape.Radial), Is.True);
            Assert.That(InputAdjustmentMath.IsAtOuterThreshold(0.5f, 0.5f, 0.98f, DeadzoneShape.Radial), Is.False);
            Assert.That(InputAdjustmentMath.IsAtOuterThreshold(0.98f, 0.0f, 0.98f, DeadzoneShape.Axial), Is.True);
            Assert.That(InputAdjustmentMath.IsAtOuterThreshold(0.7f, 0.7f, 0.98f, DeadzoneShape.Axial), Is.False);
        }

        [Test]
        public void ComputeOuterBoostFactor_RespectsDelayAndRampDuration()
        {
            Assert.That(InputAdjustmentMath.ComputeOuterBoostFactor(0.1f, 0.2f, 0.4f), Is.EqualTo(0f));
            Assert.That(InputAdjustmentMath.ComputeOuterBoostFactor(0.2f, 0.2f, 0.0f), Is.EqualTo(1f));
            Assert.That(
                InputAdjustmentMath.ComputeOuterBoostFactor(0.4f, 0.2f, 0.4f),
                Is.EqualTo(0.5f).Within(Tolerance)
            );
            Assert.That(InputAdjustmentMath.ComputeOuterBoostFactor(1.0f, 0.2f, 0.4f), Is.EqualTo(1f));
        }
    }
}
