using System.Collections.Generic;
using Box3D;
using Box3D.Hybrid;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement.Physics;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D.Tests
{
    public sealed class Box3DBackendSetupTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            MovementBackends.DefaultId = MovementBackends.PhysX;
            foreach (var obj in _created)
            {
                Object.DestroyImmediate(obj);
            }

            _created.Clear();
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            Box3DScene.DestroyWorld();
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        [Test]
        public void Selection_Box3DDeclared_UsesBox3DBackendWithoutPhysXComponents()
        {
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            Assert.That(motor.Backend, Is.TypeOf<Box3DMovementBackend>());
            Assert.That(motor.GetComponent<Rigidbody>(), Is.Null);
            Assert.That(motor.GetComponent<CapsuleCollider>(), Is.Null);
        }

        [Test]
        public void Selection_UseAsDefault_UsesBox3DBackend()
        {
            _ = Box3DWorld.Instance;
            Box3DBackend.UseAsDefault();
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            var motor = obj.AddComponent<CharacterMotor>();

            Assert.That(MovementBackends.DefaultId, Is.EqualTo(Box3DBackend.Id));
            Assert.That(motor.Backend, Is.TypeOf<Box3DMovementBackend>());
            Assert.That(obj.GetComponent<Rigidbody>(), Is.Null);
            Assert.That(obj.GetComponent<CapsuleCollider>(), Is.Null);
        }

        [Test]
        public void Selection_DefaultSettings_UsesPhysXEvenWithBox3DWorld()
        {
            _ = Box3DWorld.Instance;
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            var motor = obj.AddComponent<CharacterMotor>();

            Assert.That(motor.BackendId, Is.EqualTo(string.Empty));
            Assert.That(motor.Backend, Is.TypeOf<PhysXMovementBackend>());
        }

        [Test]
        public void Presence_ResolvesToOwningMotor()
        {
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;

            var ids = new ShapeId[8];
            var filter = new MovementQueryFilter(motor.Settings.CollisionLayers);
            var count = Box3DWorld.Instance.World.OverlapShape(motor.transform.position, new float3[] { float3.zero }, 0.1f, backend.CreateFilter(filter), ids);

            var motorSurfaces = 0;
            for (var i = 0; i < count; i++)
            {
                if (backend.ResolveSurface(ids[i]).Motor == motor)
                {
                    motorSurfaces++;
                }
            }

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            Assert.That(motorSurfaces, Is.EqualTo(1));
        }

        [Test]
        public void SurfaceResolution_PairedGameObjectAndSlopeOverride()
        {
            var motor = CreateMotor(new Vector3(0f, 5f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;
            var box = Box3DScene.CreateMirroredBox(new Vector3(0f, 0f, 0f), new Vector3(10f, 1f, 10f));
            _created.Add(box);
            var over = box.AddComponent<SlopeLimitOverride>();
            over.SlopeLimitDegrees = 65f;

            var ids = new ShapeId[8];
            var filter = new MovementQueryFilter(motor.Settings.CollisionLayers);
            var count = Box3DWorld.Instance.World.OverlapShape(new Vector3(0f, 0f, 0f), new float3[] { float3.zero }, 0.1f, backend.CreateFilter(filter), ids);

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            var surface = backend.ResolveSurface(ids[0]);
            Assert.That(surface.GameObject, Is.SameAs(box));
            Assert.That(surface.SlopeLimitOverrideDegrees, Is.EqualTo(65f));
        }

        [Test]
        public void SurfaceResolution_ColliderlessSlopeOverride()
        {
            var motor = CreateMotor(new Vector3(0f, 5f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;

            var obj = new GameObject("ColliderlessMirror");
            _created.Add(obj);
            obj.transform.position = Vector3.zero;
            obj.transform.localScale = new Vector3(10f, 1f, 10f);
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            obj.AddComponent<Box3DBoxShape>();
            var over = obj.AddComponent<SlopeLimitOverride>();
            over.SlopeLimitDegrees = 65f;

            var ids = new ShapeId[8];
            var filter = new MovementQueryFilter(motor.Settings.CollisionLayers);
            var count = Box3DWorld.Instance.World.OverlapShape(new Vector3(0f, 0f, 0f), new float3[] { float3.zero }, 0.1f, backend.CreateFilter(filter), ids);

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            var surface = backend.ResolveSurface(ids[0]);
            Assert.That(surface.GameObject, Is.SameAs(obj));
            Assert.That(surface.SlopeLimitOverrideDegrees, Is.EqualTo(65f));
        }
    }
}
