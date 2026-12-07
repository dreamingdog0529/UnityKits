using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class SlopeLimitTests
    {
        private static Vector3 NormalAt(float degrees)
        {
            var rad = degrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), Mathf.Cos(rad), 0f);
        }

        [Test]
        public void IsWithinSlopeLimit_MatchesAngleComparisonAwayFromBoundary()
        {
            float[] limits = { 0f, 30f, 50f, 90f, 120f, 180f };
            foreach (var limit in limits)
            {
                var cos = MotorMath.SlopeLimitCos(limit);
                for (var angle = 0f; angle <= 180f; angle += 0.5f)
                {
                    if (Mathf.Abs(angle - limit) < 0.05f)
                    {
                        continue;
                    }

                    var expected = angle <= limit;
                    Assert.That(
                        MotorMath.IsWithinSlopeLimit(NormalAt(angle), cos),
                        Is.EqualTo(expected),
                        $"angle={angle} limit={limit}"
                    );
                }
            }
        }

        [Test]
        public void IsWithinSlopeLimit_AtExactLimit_IsWithin()
        {
            float[] limits = { 0f, 30f, 50f, 90f, 120f, 180f };
            foreach (var limit in limits)
            {
                var cos = MotorMath.SlopeLimitCos(limit);
                Assert.That(MotorMath.IsWithinSlopeLimit(NormalAt(limit), cos), Is.True, $"limit={limit}");
            }
        }

        [Test]
        public void IsWithinSlopeLimit_JustOutsideLimit_IsNotWithin()
        {
            float[] limits = { 30f, 50f, 90f };
            foreach (var limit in limits)
            {
                var cos = MotorMath.SlopeLimitCos(limit);
                Assert.That(MotorMath.IsWithinSlopeLimit(NormalAt(limit - 0.1f), cos), Is.True, $"limit={limit}");
                Assert.That(MotorMath.IsWithinSlopeLimit(NormalAt(limit + 0.1f), cos), Is.False, $"limit={limit}");
            }
        }

        [Test]
        public void IsWithinSlopeLimit_ScalesNormalBeforeComparing()
        {
            var cos = MotorMath.SlopeLimitCos(50f);
            Assert.That(MotorMath.IsWithinSlopeLimit(NormalAt(40f) * 3f, cos), Is.True);
            Assert.That(MotorMath.IsWithinSlopeLimit(NormalAt(60f) * 3f, cos), Is.False);
        }

        [Test]
        public void IsWithinSlopeLimit_ZeroNormal_IsWithin()
        {
            Assert.That(MotorMath.IsWithinSlopeLimit(Vector3.zero, MotorMath.SlopeLimitCos(50f)), Is.True);
        }

        [Test]
        public void SurfaceSlopeLimitCos_FollowsCurrentLimitValue()
        {
            var gameObject = new GameObject("SlopeLimitSurface");
            try
            {
                var over = gameObject.AddComponent<SlopeLimitOverride>();
                over.SlopeLimitDegrees = 50f;
                var surface = new MovementSurface(gameObject);
                var settings = new MotorSettings();

                Assert.That(
                    MotorMath.EffectiveSlopeLimitCos(surface, settings),
                    Is.EqualTo(Mathf.Cos(50f * Mathf.Deg2Rad)).Within(0.0001f)
                );
                Assert.That(MotorMath.IsWithinSlopeLimit(surface, NormalAt(50f), settings), Is.True);
                Assert.That(MotorMath.IsWithinSlopeLimit(surface, NormalAt(51f), settings), Is.False);

                over.SlopeLimitDegrees = 60f;
                Assert.That(
                    MotorMath.EffectiveSlopeLimitCos(surface, settings),
                    Is.EqualTo(Mathf.Cos(60f * Mathf.Deg2Rad)).Within(0.0001f)
                );
                Assert.That(MotorMath.IsWithinSlopeLimit(surface, NormalAt(55f), settings), Is.True);
            }
            finally
            {
                Object.DestroyImmediate(gameObject);
            }
        }
    }
}
