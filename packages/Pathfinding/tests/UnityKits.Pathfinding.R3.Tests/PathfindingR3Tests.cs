using System.Collections.Generic;
using NUnit.Framework;
using R3;

namespace UnityKits.Pathfinding.R3.Tests
{
    public sealed class PathfindingR3Tests
    {
        private static readonly uint[] _initialVersion = { 1u };
        private static readonly uint[] _updatedVersions = { 1u, 2u };
        private static readonly uint[] _secondVersionOnly = { 2u };

        [Test]
        public void ObserveEvents_DeliverNotificationsAndCleanUpOnDispose()
        {
            using var world = new InMemoryPathfindingWorld();
            var completed = new List<PathCompletedEventArgs>();
            var invalidated = new List<PathInvalidatedEventArgs>();
            var versions = new List<uint>();

            var sub1 = world.ObservePathCompleted().Subscribe(completed.Add);
            var sub2 = world.ObservePathInvalidated().Subscribe(invalidated.Add);
            var sub3 = world.ObserveWorldVersion(replayCurrent: true).Subscribe(versions.Add);

            Assert.That(versions, Is.EqualTo(_initialVersion));

            var profile = AgentProfile.Ground();
            var handle = world.RequestPath(NavVec3.Zero, new NavVec3(3f, 0f, 0f), in profile);
            world.Tick();

            Assert.That(completed.Count, Is.EqualTo(1));
            Assert.That(completed[0].Handle, Is.EqualTo(handle));

            world.MarkRegionDirty(new NavBounds(NavVec3.Zero, NavVec3.One));
            world.Tick();

            Assert.That(versions, Is.EqualTo(_updatedVersions));
            Assert.That(invalidated.Count, Is.EqualTo(1));
            Assert.That(invalidated[0].Handle, Is.EqualTo(handle));

            // Dispose subscriptions and verify subsequent events deliver zero additional notifications
            sub1.Dispose();
            sub2.Dispose();
            sub3.Dispose();

            var handleAfterDispose = world.RequestPath(NavVec3.Zero, new NavVec3(5f, 0f, 0f), in profile);
            world.Tick();
            world.MarkRegionDirty(new NavBounds(NavVec3.Zero, NavVec3.One));
            world.Tick();

            Assert.That(handleAfterDispose.IsValid, Is.True);
            Assert.That(completed.Count, Is.EqualTo(1), "ObservePathCompleted must stop notifying after Dispose");
            Assert.That(invalidated.Count, Is.EqualTo(1), "ObservePathInvalidated must stop notifying after Dispose");
            Assert.That(
                versions,
                Is.EqualTo(_updatedVersions),
                "ObserveWorldVersion must stop notifying after Dispose"
            );
        }

        [Test]
        public void ObserveWorldVersion_WithoutReplay_EmitsOnlyOnUpdates()
        {
            using var world = new InMemoryPathfindingWorld();
            var versions = new List<uint>();

            var sub = world.ObserveWorldVersion(replayCurrent: false).Subscribe(versions.Add);
            Assert.That(versions, Is.Empty);

            world.MarkRegionDirty(new NavBounds(NavVec3.Zero, NavVec3.One));
            world.Tick();
            Assert.That(versions, Is.EqualTo(_secondVersionOnly));

            sub.Dispose();
            world.MarkRegionDirty(new NavBounds(NavVec3.Zero, NavVec3.One));
            world.Tick();
            Assert.That(
                versions,
                Is.EqualTo(_secondVersionOnly),
                "Disposed version subscription must not receive updates"
            );
        }
    }
}
