using NUnit.Framework;
using UnityEngine;

namespace UnityKits.Movement.Tests
{
    public sealed class PathFollowerTests
    {
        private static readonly Vector3[] _corners =
        {
            new Vector3(0f, 0f, 0f),
            new Vector3(5f, 0f, 0f),
            new Vector3(5f, 0f, 5f),
        };

        private static PathFollower CreateFollower()
        {
            var follower = new PathFollower();
            follower.SetPath(_corners);
            return follower;
        }

        [Test]
        public void Advance_ReachesFinalCorner()
        {
            var follower = CreateFollower();
            follower.Advance(new Vector3(0.1f, 0f, 0f), 0.3f, 0.3f);
            follower.Advance(new Vector3(4.9f, 0f, 0f), 0.3f, 0.3f);

            var arrived = follower.Advance(new Vector3(5f, 0f, 4.8f), 0.3f, 0.3f);

            Assert.That(arrived, Is.True);
        }

        [Test]
        public void Advance_SkipsReachedCorners()
        {
            var follower = CreateFollower();
            follower.Advance(new Vector3(0.1f, 0f, 0f), 0.3f, 0.3f);

            follower.Advance(new Vector3(5f, 0f, 0.1f), 0.3f, 0.3f);

            Assert.That(follower.CurrentCorner, Is.EqualTo(new Vector3(5f, 0f, 5f)));
        }

        [Test]
        public void Advance_FinalCornerUsesStoppingDistance()
        {
            var position = new Vector3(5f, 0f, 4.5f);

            var wide = CreateFollower();
            wide.Advance(new Vector3(0.1f, 0f, 0f), 0.3f, 0.6f);
            wide.Advance(new Vector3(4.9f, 0f, 0f), 0.3f, 0.6f);
            Assert.That(wide.Advance(position, 0.3f, 0.6f), Is.True);

            var narrow = CreateFollower();
            narrow.Advance(new Vector3(0.1f, 0f, 0f), 0.3f, 0.3f);
            narrow.Advance(new Vector3(4.9f, 0f, 0f), 0.3f, 0.3f);
            Assert.That(narrow.Advance(position, 0.3f, 0.3f), Is.False);
        }

        [Test]
        public void RemainingDistance_SumsSegments()
        {
            var follower = CreateFollower();

            Assert.That(follower.RemainingDistance(new Vector3(0f, 0f, 0f)), Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void RemainingDistance_IgnoresHeight()
        {
            var follower = CreateFollower();

            Assert.That(follower.RemainingDistance(new Vector3(0f, 1f, 0f)), Is.EqualTo(10f).Within(0.01f));
        }

        [Test]
        public void Advance_DoesNotStopEarlyAtIntermediateCornerWhenStoppingDistanceExceedsCornerReachDistance()
        {
            var follower = CreateFollower();

            Assert.That(follower.Advance(new Vector3(0.1f, 0f, 0f), 0.3f, 1.5f), Is.False);
            Assert.That(follower.CurrentCorner, Is.EqualTo(new Vector3(5f, 0f, 0f)));

            var arrivedAtIntermediate = follower.Advance(new Vector3(4f, 0f, 0f), 0.3f, 1.5f);

            Assert.That(arrivedAtIntermediate, Is.False);
            Assert.That(follower.CurrentCorner, Is.EqualTo(new Vector3(5f, 0f, 0f)));

            Assert.That(follower.Advance(new Vector3(4.9f, 0f, 0f), 0.3f, 1.5f), Is.False);
            Assert.That(follower.CurrentCorner, Is.EqualTo(new Vector3(5f, 0f, 5f)));
            Assert.That(follower.Advance(new Vector3(5f, 0f, 4f), 0.3f, 1.5f), Is.True);
        }

        [Test]
        public void SetPath_WithCount_UsesOnlyValidPrefix()
        {
            var follower = new PathFollower();
            var buffer = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(5f, 0f, 0f),
                new Vector3(100f, 0f, 0f),
                new Vector3(200f, 0f, 0f),
            };

            follower.SetPath(buffer, 2);

            Assert.That(follower.RemainingDistance(new Vector3(0f, 0f, 0f)), Is.EqualTo(5f).Within(0.01f));
            Assert.That(follower.Advance(new Vector3(0f, 0f, 0f), 0.3f, 0.3f), Is.False);
            Assert.That(follower.Advance(new Vector3(4.8f, 0f, 0f), 0.3f, 0.3f), Is.True);
        }

        [Test]
        public void Clear_RemovesPath()
        {
            var follower = CreateFollower();
            follower.Clear();

            Assert.That(follower.HasPath, Is.False);
            Assert.That(follower.RemainingDistance(new Vector3(0f, 0f, 0f)), Is.EqualTo(0f));
        }
    }
}
