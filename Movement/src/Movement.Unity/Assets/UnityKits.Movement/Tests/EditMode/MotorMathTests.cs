using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class MotorMathTests
    {
        [Test]
        public void StepPlanarVelocity_FromRest_MovesTowardDesiredWithinCap()
        {
            var result = MotorMath.StepPlanarVelocity(
                Vector3.zero,
                new Vector3(5f, 0f, 0f),
                20f,
                8f,
                0.02f
            );

            Assert.That(result.x, Is.GreaterThan(0f));
            Assert.That(result.magnitude, Is.LessThanOrEqualTo(5f));
            Assert.That(result.x, Is.EqualTo(0.4f).Within(0.0001f));
        }

        [Test]
        public void StepPlanarVelocity_WithNoInput_FrictionOnlyStop_DecreasesSpeed()
        {
            var result = MotorMath.StepPlanarVelocity(
                new Vector3(5f, 0f, 0f),
                Vector3.zero,
                20f,
                8f,
                0.02f
            );

            Assert.That(result.magnitude, Is.LessThan(5f));
            Assert.That(result.magnitude, Is.GreaterThan(0f));
        }

        [Test]
        public void StepPlanarVelocity_DoesNotOvershootDesired()
        {
            var result = MotorMath.StepPlanarVelocity(
                new Vector3(4.9f, 0f, 0f),
                new Vector3(5f, 0f, 0f),
                20f,
                0f,
                0.02f
            );

            Assert.That(result, Is.EqualTo(new Vector3(5f, 0f, 0f)));
        }

        [Test]
        public void StepFallSpeed_IntegratesGravity()
        {
            Assert.That(
                MotorMath.StepFallSpeed(0f, -9.81f, 40f, 1f),
                Is.EqualTo(-9.81f).Within(0.0001f)
            );
        }

        [Test]
        public void StepFallSpeed_ClampsAtMaxFallSpeed()
        {
            Assert.That(
                MotorMath.StepFallSpeed(-39f, -9.81f, 40f, 1f),
                Is.EqualTo(-40f).Within(0.0001f)
            );
        }

        [Test]
        public void CutJumpRise_WhileRising_ScalesVelocity()
        {
            Assert.That(MotorMath.CutJumpRise(6.5f, 0.5f), Is.EqualTo(3.25f).Within(0.0001f));
        }

        [Test]
        public void CutJumpRise_WhileFalling_Unchanged()
        {
            Assert.That(MotorMath.CutJumpRise(-2f, 0.5f), Is.EqualTo(-2f).Within(0.0001f));
        }

        [Test]
        public void Explosion_AtOriginThrowsUp()
        {
            var result = MotorMath.ExplosionDeltaVelocity(
                new Vector3(1f, 2f, 3f),
                new Vector3(1f, 2f, 3f),
                10f,
                5f,
                2f
            );

            Assert.That(result, Is.EqualTo(new Vector3(0f, 5f, 0f)));
        }

        [Test]
        public void Explosion_HalfRadiusHalfStrength()
        {
            var result = MotorMath.ExplosionDeltaVelocity(
                new Vector3(2.5f, 0f, 0f),
                Vector3.zero,
                10f,
                5f,
                2f
            );

            Assert.That(result.x, Is.EqualTo(2.5f).Within(0.0001f));
            Assert.That(result.y, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(result.z, Is.EqualTo(0f).Within(0.0001f));
        }

        [Test]
        public void Explosion_BeyondRadiusIsZero()
        {
            var result = MotorMath.ExplosionDeltaVelocity(
                new Vector3(6f, 0f, 0f),
                Vector3.zero,
                10f,
                5f,
                2f
            );

            Assert.That(result, Is.EqualTo(Vector3.zero));
        }
    }
}
