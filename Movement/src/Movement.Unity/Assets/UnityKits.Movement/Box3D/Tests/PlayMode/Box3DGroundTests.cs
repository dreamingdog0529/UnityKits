using System.Collections;
using System.Collections.Generic;
using Box3D.Hybrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
    // PhysX 側の GroundProbeTests / CharacterMotorTests の地形シナリオを
    // 鏡のある形状に置き換えた移植。主張は原典とそろえる。
    public sealed class Box3DGroundTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private MotorSettings _settings;

        [SetUp]
        public void SetUp()
        {
            _settings = new MotorSettings();
        }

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

        private GameObject CreateFloor(Vector3 position, Vector3 size, float zRotationDegrees = 0f)
        {
            var floor = Box3DScene.CreateMirroredBox(position, size, zRotationDegrees);
            _created.Add(floor);
            return floor;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        // 探査用のバックエンドを持つモーター。探査位置とは無関係な場所に置く。
        private CharacterMotor CreateProbeMotor()
        {
            return CreateMotor(new Vector3(0f, 30f, 0f));
        }

        private GroundInfo ProbeAt(CharacterMotor motor, Vector3 capsuleCenter)
        {
            return GroundProbe.Probe(
                motor.Backend,
                capsuleCenter,
                _settings.Radius,
                _settings.Height,
                0.3f,
                _settings
            );
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_OnFlatFloor_FindsWalkableGround()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(motor, new Vector3(0f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.SlopeDegrees, Is.EqualTo(0f).Within(0.1f));
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_OnSlopeSteeperThanLimit_IsNotWalkable()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f), 55f);
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(motor, new Vector3(0f, 1.9f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.SlopeDegrees, Is.EqualTo(55f).Within(1f));
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_SlopeOverride_RaisesLimit()
        {
            var floor = CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f), 55f);
            var over = floor.AddComponent<SlopeLimitOverride>();
            over.SlopeLimitDegrees = 60f;
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(motor, new Vector3(0f, 1.9f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_PerchWithinTolerance_IsWalkable()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(motor, new Vector3(0.3f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_PerchBeyondTolerance_FindsNoGround()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            var info = ProbeAt(motor, new Vector3(0.6f, 1f, 0f));

            Assert.That(info.Found, Is.False);
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator Box3D_Probe_PerchRule_RejectsBeyondCustomOffset()
        {
            CreateFloor(new Vector3(-5f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var motor = CreateProbeMotor();
            yield return new WaitForFixedUpdate();

            _settings.PerchOffset = 0.2f;
            var info = ProbeAt(motor, new Vector3(0.3f, 1f, 0f));

            Assert.That(info.Found, Is.True);
            Assert.That(info.IsWalkable, Is.False);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_SpawnedOnFloor_StartsGrounded()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            yield return Box3DScene.WaitSteps(2);

            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_FallsAndLands_BecomesGrounded()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));

            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.False);

            var landed = false;
            for (var i = 0; i < 150 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = motor.IsGrounded;
            }

            Assert.That(landed, Is.True);

            yield return Box3DScene.WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.IsGroundedState.CurrentValue, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_MirroredOwnCapsule_DoesNotBlockMotor()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            // モーター自身のカプセルを鏡にしてしまった場合。存在は
            // プレゼンスで足りるため、鏡の形状が自分に当たってはならない。
            var body = motor.gameObject.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            motor.gameObject.AddComponent<Box3DCapsuleShape>();

            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(30);

            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.x, Is.GreaterThan(1.5f));
        }

        [UnityTest]
        public IEnumerator Box3D_FastFall_OnThinFloor_DoesNotTunnel()
        {
            // 厚さ 0.3m の床。上面は y=0。
            CreateFloor(new Vector3(0f, -0.15f, 0f), new Vector3(20f, 0.3f, 20f));
            var motor = CreateMotor(new Vector3(0f, 30f, 0f));

            var minY = float.MaxValue;
            var landed = false;
            for (var i = 0; i < 300 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                minY = Mathf.Min(minY, motor.transform.position.y);
                landed = motor.IsGrounded;
            }

            Assert.That(landed, Is.True);
            Assert.That(minY, Is.GreaterThanOrEqualTo(0.95f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_WalksAtMaxSpeed()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.up);

            yield return Box3DScene.WaitSteps(50);

            var planar = new Vector2(motor.Velocity.x, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.EqualTo(5f).Within(0.5f));
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_SlidesAlongWall()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateFloor(new Vector3(0f, 1f, 3f), new Vector3(40f, 3f, 1f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(new Vector2(1f, 1f));

            yield return Box3DScene.WaitSteps(50);

            Assert.That(motor.transform.position.z, Is.LessThan(2.1f));
            Assert.That(motor.transform.position.x, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_CannotClimbSteepSlope()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateFloor(new Vector3(2.5f, -1.2f, 0f), new Vector3(14f, 1f, 6f), 55f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(2f));
            Assert.That(motor.transform.position.y - 1f, Is.LessThan(0.2f));
        }

        [UnityTest]
        public IEnumerator Box3D_HeightAboveGround_MeasuresFeetToFloor()
        {
            CreateFloor(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));

            Assert.That(motor.TryGetHeightAboveGround(10f, out var height), Is.True);
            Assert.That(height, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.TryGetHeightAboveGround(1f, out _), Is.False);
            yield return null;
        }
    }
}
