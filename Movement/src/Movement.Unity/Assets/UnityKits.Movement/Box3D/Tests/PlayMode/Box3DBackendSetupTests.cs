using System.Collections.Generic;
using Box3D;
using Box3D.Hybrid;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D.Tests
{
    // バックエンドの選択・プレゼンス・素性解決の検証。選択は読み込み時の
    // 登録が担うため、ここでは物理ステップを回さない同期テストだけに絞る。
    public sealed class Box3DBackendSetupTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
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
        public void Selection_WithBox3DWorld_UsesBox3DBackend()
        {
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            Assert.That(motor.Backend, Is.TypeOf<Box3DMovementBackend>());
        }

        [Test]
        public void Selection_WithoutBox3DWorld_UsesPhysX()
        {
            Box3DScene.DestroyWorld();
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            var motor = obj.AddComponent<CharacterMotor>();

            Assert.That(motor.Backend, Is.TypeOf<PhysXMovementBackend>());
        }

        [Test]
        public void Selection_MirrorExistsBeforeMotorAwake_UsesBox3DBackend()
        {
            Box3DScene.DestroyWorld();
            // 鏡の部品は存在するが、まだ Awake が走っておらずワールドも無い。
            // 保存されたシーンでモーターが鏡より先に目覚める場合にあたる。
            var mirror = Box3DScene.CreateMirroredBoxInactive(
                new Vector3(0f, -0.5f, 0f),
                new Vector3(10f, 1f, 10f)
            );
            _created.Add(mirror);

            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, 1f, 0f);
            var motor = obj.AddComponent<CharacterMotor>();

            Assert.That(motor.Backend, Is.TypeOf<Box3DMovementBackend>());
        }

        [Test]
        public void Presence_ResolvesToOwningMotor()
        {
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;

            var ids = new ShapeId[8];
            var count = Box3DWorld.Instance.World.OverlapShape(
                motor.transform.position,
                new float3[] { float3.zero },
                0.1f,
                backend.CreateFilter(motor.Settings),
                ids
            );

            var motorSurfaces = 0;
            for (var i = 0; i < count; i++)
            {
                if (backend.ResolveSurface(ids[i]).OtherMotor == motor)
                {
                    motorSurfaces++;
                }
            }

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            Assert.That(motorSurfaces, Is.EqualTo(1));
        }

        [Test]
        public void SurfaceResolution_PairedColliderAndSlopeOverride()
        {
            var motor = CreateMotor(new Vector3(0f, 5f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;
            var box = Box3DScene.CreateMirroredBox(
                new Vector3(0f, 0f, 0f),
                new Vector3(10f, 1f, 10f)
            );
            _created.Add(box);
            var over = box.AddComponent<SlopeLimitOverride>();
            over.SlopeLimitDegrees = 65f;

            var ids = new ShapeId[8];
            var count = Box3DWorld.Instance.World.OverlapShape(
                new Vector3(0f, 0f, 0f),
                new float3[] { float3.zero },
                0.1f,
                backend.CreateFilter(motor.Settings),
                ids
            );

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            var surface = backend.ResolveSurface(ids[0]);
            Assert.That(surface.Collider, Is.SameAs(box.GetComponent<BoxCollider>()));
            Assert.That(surface.GetSlopeLimitDegrees(motor.Settings), Is.EqualTo(65f));
        }

        [Test]
        public void SurfaceResolution_ColliderlessSlopeOverride()
        {
            var motor = CreateMotor(new Vector3(0f, 5f, 0f));
            var backend = (Box3DMovementBackend)motor.Backend;

            // Unity コライダーの無い鏡。上書きは対のコライダーではなく
            // 解決した GameObject から読めなければならない。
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
            var count = Box3DWorld.Instance.World.OverlapShape(
                new Vector3(0f, 0f, 0f),
                new float3[] { float3.zero },
                0.1f,
                backend.CreateFilter(motor.Settings),
                ids
            );

            Assert.That(count, Is.GreaterThanOrEqualTo(1));
            var surface = backend.ResolveSurface(ids[0]);
            Assert.That(surface.Collider, Is.Null);
            Assert.That(surface.GetSlopeLimitDegrees(motor.Settings), Is.EqualTo(65f));
        }
    }
}
