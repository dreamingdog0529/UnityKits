using NUnit.Framework;
using UnityKits.Pathfinding.AStar;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class AgentProfileTests
    {
        [Test]
        public void CreateGround_SanitizesInvalidValues()
        {
            var profile = AgentProfile.Ground(
                radius: float.NaN,
                height: -5f,
                maxSlopeAngleDegrees: 120f,
                maxStepHeight: float.PositiveInfinity,
                maxDropHeight: -1f
            );

            Assert.That(profile.Mode, Is.EqualTo(LocomotionMode.Ground));
            Assert.That(profile.Radius, Is.EqualTo(0f));
            Assert.That(profile.Height, Is.EqualTo(0f));
            Assert.That(profile.MaxSlopeAngleDegrees, Is.EqualTo(89f));
            Assert.That(profile.MaxStepHeight, Is.EqualTo(0f));
            Assert.That(profile.MaxDropHeight, Is.EqualTo(0f));
        }

        [Test]
        public void CreateSurface_SetsDefaultsAndAllowsAreas()
        {
            var profile = AgentProfile.Surface();
            Assert.That(profile.Mode, Is.EqualTo(LocomotionMode.Surface));
            Assert.That(profile.MaxSurfaceAngleDeltaDegrees, Is.EqualTo(95f));
            Assert.That(profile.AllowsArea(0), Is.True);
            Assert.That(profile.GetAreaCostMultiplier(0), Is.EqualTo(1f));
        }

        [Test]
        public void CreateAir_SetsDefaults()
        {
            var profile = AgentProfile.Air();
            Assert.That(profile.Mode, Is.EqualTo(LocomotionMode.Air));
            Assert.That(profile.Smoothing, Is.EqualTo(PathSmoothingMode.StringPullAndCurve));
            Assert.That(profile.PreferredWallClearance, Is.EqualTo(1f));
        }
    }
}
