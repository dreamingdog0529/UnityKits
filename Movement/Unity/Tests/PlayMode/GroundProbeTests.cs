using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class GroundProbeTests
    {
        private MotorSettings _settings;
        private GroundProbe _probe;
        private MovementPhysics _physics;
        private readonly List<GameObject> _created = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            _settings = new MotorSettings();
            _probe = new GroundProbe();
            _physics = new MovementPhysics(null);
        }

        private GameObject CreateFloor(Vector3 position, Vector3 size, float zRotationDegrees = 0f)
        {
            var floor = new GameObject("Floor");
            _created.Add(floor);
            floor.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, 0f, zRotationDegrees));
            var collider = floor.AddComponent<BoxCollider>();
            collider.size = size;
            PhysXBridge.PhysXWorldMirrorService.MarkDirty();
            return floor;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
            PhysXBridge.PhysXWorldMirrorService.MarkDirty();
        }

        private GroundInfo ProbeAt(Vector3 capsuleCenter)
        {
            return _probe.Probe(_physics, capsuleCenter, _settings.Radius, _settings.Height, 0.3f, _settings);
        }

        [UnityTest]
        public IEnumerator Probe_OnFlatFloor_FindsWalkableGround()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.SlopeDegrees, Is.EqualTo(0f).Within(0.1f));
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Probe_RestingContact_StillFindsFloor()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Probe_OnSlopeSteeperThanLimit_IsNotWalkable()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f), 55f);
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1.9f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.SlopeDegrees, Is.EqualTo(55f).Within(1f));
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator Probe_SlopeOverride_RaisesLimit()
        {
            var floor = CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f), 55f);
            var over = floor.AddComponent<SlopeLimitOverride>();
            over.SlopeLimitDegrees = 60f;
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1.9f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Probe_IgnoresTriggers()
        {
            var floor = CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            floor.GetComponent<BoxCollider>().isTrigger = true;
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1f, 0f));

            Assert.That(info.Found, Is.False);
        }

        [UnityTest]
        public IEnumerator Probe_PerchWithinTolerance_IsWalkable()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0.3f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Probe_PerchBeyondTolerance_FindsNoGround()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0.6f, 1f, 0f));

            Assert.That(info.Found, Is.False);
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator Probe_PerchRule_RejectsBeyondCustomOffset()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            _settings.Grounding.PerchOffset = 0.2f;
            var info = ProbeAt(new Vector3(0.3f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator DefaultProbe_ResolvesSurface()
        {
            var floor = CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.GameObject, Is.SameAs(floor));
            Assert.That(info.Normal.y, Is.GreaterThan(0.99f));
            Assert.That(info.Point.y, Is.EqualTo(0f).Within(0.05f));
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Probe_CornerContact_DoesNotHideLowerWalkableSurface()
        {
            var floor = CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateFloor(new Vector3(0.92f, -0.2f, 0f), new Vector3(1f, 1f, 4f));
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(new Vector3(0f, 1.25f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
            Assert.That(info.SlopeDegrees, Is.EqualTo(0f).Within(1f));
            Assert.That(info.Point.y, Is.EqualTo(0f).Within(0.05f));
            Assert.That(info.GameObject, Is.SameAs(floor));
        }
    }
}
