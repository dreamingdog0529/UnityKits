using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Camera.Tests
{
    public sealed class FollowCameraMathTests
    {
        [Test]
        public void ClampDistance_BelowMin_ReturnsMin()
        {
            Assert.That(FollowCameraMath.ClampDistance(0.5f), Is.EqualTo(2f));
        }

        [Test]
        public void ClampDistance_AboveMax_ReturnsMax()
        {
            Assert.That(FollowCameraMath.ClampDistance(30f), Is.EqualTo(10f));
        }

        [Test]
        public void ClampDistance_Inside_ReturnsValue()
        {
            Assert.That(FollowCameraMath.ClampDistance(5f), Is.EqualTo(5f));
        }

        [Test]
        public void Offset_NoAngles_IsStraightBehind()
        {
            var offset = FollowCameraMath.Offset(0f, 0f, 5f);
            Assert.That(offset.x, Is.EqualTo(0f).Within(0.001f));
            Assert.That(offset.y, Is.EqualTo(0f).Within(0.001f));
            Assert.That(offset.z, Is.EqualTo(-5f).Within(0.001f));
        }

        [Test]
        public void Offset_Pitch20_RaisesCamera()
        {
            var offset = FollowCameraMath.Offset(0f, 20f, 5f);
            Assert.That(offset.y, Is.EqualTo(1.71f).Within(0.01f));
            Assert.That(offset.z, Is.EqualTo(-4.70f).Within(0.01f));
            Assert.That(offset.magnitude, Is.EqualTo(5f).Within(0.001f));
        }

        [Test]
        public void Offset_PitchBeyond80_IsClamped()
        {
            var clamped = FollowCameraMath.Offset(0f, 80f, 5f);
            var beyond = FollowCameraMath.Offset(0f, 120f, 5f);
            Assert.That(beyond.y, Is.EqualTo(clamped.y).Within(0.001f));
            Assert.That(beyond.z, Is.EqualTo(clamped.z).Within(0.001f));
        }

        [Test]
        public void Offset_Yaw90_IsToTheSide()
        {
            var offset = FollowCameraMath.Offset(90f, 0f, 5f);
            Assert.That(offset.x, Is.EqualTo(-5f).Within(0.001f));
            Assert.That(offset.z, Is.EqualTo(0f).Within(0.001f));
        }

        [Test]
        public void Offset_DistanceBeyondMax_IsClamped()
        {
            var offset = FollowCameraMath.Offset(0f, 0f, 25f);
            Assert.That(offset.magnitude, Is.EqualTo(10f).Within(0.001f));
        }

        [Test]
        public void ResolveDistance_HitPullsIn()
        {
            Assert.That(
                FollowCameraMath.ResolveDistance(5f, 3f, 0.05f),
                Is.EqualTo(2.95f).Within(0.001f)
            );
        }

        [Test]
        public void ResolveDistance_HitBeyondDesiredKeepsDesired()
        {
            Assert.That(FollowCameraMath.ResolveDistance(5f, 100f, 0.05f), Is.EqualTo(5f));
        }

        [Test]
        public void ResolveDistance_PointBlankFloorsAtMinimum()
        {
            Assert.That(FollowCameraMath.ResolveDistance(5f, 0.02f, 0.05f), Is.EqualTo(0.1f));
        }
    }
}
