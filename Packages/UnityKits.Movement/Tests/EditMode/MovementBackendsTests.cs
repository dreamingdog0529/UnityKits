using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityKits.Movement.Physics;

namespace UnityKits.Movement.Tests
{
    public sealed class MovementBackendsTests
    {
        private const string CustomId = "TestCustomBackend";

        private sealed class DummyBackend : IMovementBackend
        {
            public int CastCapsule(Vector3 top, Vector3 bottom, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int CastSphere(Vector3 center, float radius, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int CastRay(Vector3 origin, Vector3 direction, float distance, MovementQueryFilter filter, Span<MovementHit> hits) => 0;

            public int OverlapCapsule(Vector3 top, Vector3 bottom, float radius, MovementQueryFilter filter, Span<IMovementSurface> surfaces) => 0;

            public void AttachPresence(Vector3 position, Quaternion rotation, float radius, float height) { }

            public void SyncPose(Vector3 position, Quaternion rotation, float height) { }

            public void DetachPresence() { }

            public void Dispose() { }
        }

        [TearDown]
        public void TearDown()
        {
            MovementBackends.Unregister(CustomId);
            MovementBackends.DefaultId = MovementBackends.PhysX;
        }

        [Test]
        public void PhysX_IsRegisteredByDefault()
        {
            Assert.That(MovementBackends.IsRegistered(MovementBackends.PhysX), Is.True);
            Assert.That(MovementBackends.DefaultId, Is.EqualTo(MovementBackends.PhysX));
            Assert.That(MovementBackends.RegisteredIds, Does.Contain(MovementBackends.PhysX));
        }

        [Test]
        public void RegisterAndUnregister_UpdatesRegistry()
        {
            MovementBackends.Register(CustomId, _ => new DummyBackend());

            Assert.That(MovementBackends.IsRegistered(CustomId), Is.True);
            Assert.That(MovementBackends.RegisteredIds.Contains(CustomId), Is.True);

            var created = MovementBackends.Create(CustomId, default);
            Assert.That(created, Is.TypeOf<DummyBackend>());
            created.Dispose();

            Assert.That(MovementBackends.Unregister(CustomId), Is.True);
            Assert.That(MovementBackends.IsRegistered(CustomId), Is.False);
            Assert.That(MovementBackends.Unregister(CustomId), Is.False);
        }

        [Test]
        public void Create_UnregisteredBackend_ThrowsInvalidOperationException()
        {
            var ex = Assert.Throws<InvalidOperationException>(() => MovementBackends.Create("MissingBackend", default));

            Assert.That(ex.Message, Does.Contain("MissingBackend"));
            Assert.That(ex.Message, Does.Contain(MovementBackends.PhysX));
        }

        [Test]
        public void Register_InvalidArgs_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => MovementBackends.Register(null, _ => new DummyBackend()));
            Assert.Throws<ArgumentException>(() => MovementBackends.Register("   ", _ => new DummyBackend()));
            Assert.Throws<ArgumentNullException>(() => MovementBackends.Register(CustomId, null));
            Assert.Throws<ArgumentNullException>(() => MovementBackends.DefaultId = null);
            Assert.Throws<ArgumentException>(() => MovementBackends.DefaultId = "");
        }

        [Test]
        public void GroundInfo_And_LandingInfo_Equality()
        {
            var go = new GameObject("Floor");
            try
            {
                var a = new GroundInfo(true, Vector3.one, Vector3.up, go, 15f, true);
                var b = new GroundInfo(true, Vector3.one, Vector3.up, go, 15f, true);
                var c = new GroundInfo(true, Vector3.zero, Vector3.up, go, 15f, true);

                Assert.That(a == b, Is.True);
                Assert.That(a != b, Is.False);
                Assert.That(a.Equals(b), Is.True);
                Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
                Assert.That(a == c, Is.False);
                Assert.That(a != c, Is.True);

                var la = new LandingInfo(7.5f, a);
                var lb = new LandingInfo(7.5f, b);
                var lc = new LandingInfo(3.0f, a);

                Assert.That(la == lb, Is.True);
                Assert.That(la != lb, Is.False);
                Assert.That(la.GetHashCode(), Is.EqualTo(lb.GetHashCode()));
                Assert.That(la == lc, Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
