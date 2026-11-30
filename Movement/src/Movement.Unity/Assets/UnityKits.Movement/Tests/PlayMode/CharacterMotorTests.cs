using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
        }

        private GameObject CreateBox(
            Vector3 position,
            Vector3 size,
            float zRotationDegrees = 0f,
            bool isTrigger = false
        )
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(0f, 0f, zRotationDegrees);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            collider.isTrigger = isTrigger;
            return obj;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Motor_FallsAndLands_BecomesGrounded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));

            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.False);

            var landed = false;
            for (var i = 0; i < 150 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = motor.IsGrounded;
            }

            Assert.That(landed, Is.True);

            // 接地判定が立ってから、張り付きで沈み切るまで待つ。
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.IsGroundedState.CurrentValue, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Motor_SpawnedOnFloor_StartsGrounded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            yield return WaitSteps(2);

            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Motor_WalksAtMaxSpeed()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.up);

            yield return WaitSteps(50);

            var planar = new Vector2(motor.Velocity.x, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.EqualTo(5f).Within(0.5f));
        }

        [UnityTest]
        public IEnumerator Motor_StopsByFrictionOnly()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.up);
            yield return WaitSteps(30);

            motor.Move(Vector2.zero);
            // 摩擦だけなら、最初の1ステップで 5 * exp(-8 * 0.02) = 約4.26 になる。
            // 加速度による減速が混ざると、これより速く落ちる。
            yield return new WaitForFixedUpdate();
            var firstStepSpeed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(firstStepSpeed, Is.EqualTo(4.26f).Within(0.07f));

            var previous = float.MaxValue;
            for (var i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
                var speed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
                Assert.That(speed, Is.LessThan(previous));
                previous = speed;
            }

            yield return WaitSteps(95);
            var finalSpeed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(finalSpeed, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator Motor_DiagonalInput_ClampsToMaxSpeed()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(new Vector2(1f, 1f));

            yield return WaitSteps(50);

            var planar = new Vector2(motor.Velocity.x, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.LessThanOrEqualTo(5.5f));
            Assert.That(planar.magnitude, Is.GreaterThan(4f));
        }

        [UnityTest]
        public IEnumerator Motor_SlidesAlongWall()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateBox(new Vector3(0f, 1f, 3f), new Vector3(40f, 3f, 1f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(new Vector2(1f, 1f));

            yield return WaitSteps(50);

            Assert.That(motor.transform.position.z, Is.LessThan(2.1f));
            Assert.That(motor.transform.position.x, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator Motor_RotatesTowardMovement()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(25);

            Assert.That(Vector3.Dot(motor.transform.forward, Vector3.right), Is.GreaterThan(0.99f));
        }

        [UnityTest]
        public IEnumerator Motor_CannotClimbSteepSlope()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            // 55度の斜面。頂面は x=2.7 付近で床に接し、+X へ向かって上がる。
            CreateBox(new Vector3(2.5f, -1.2f, 0f), new Vector3(14f, 1f, 6f), 55f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(2f));
            Assert.That(motor.transform.position.y - 1f, Is.LessThan(0.2f));
        }

        [UnityTest]
        public IEnumerator Motor_IgnoresTriggerColliders()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateBox(new Vector3(2.5f, 1f, 0f), new Vector3(2f, 2f, 2f), 0f, true);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(3.5f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Motor_IdleOnWalkableSlope_DoesNotDrift()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            // 30度の斜面（歩ける範囲）。+X へ向かって上がる。
            CreateBox(new Vector3(2.5f, -1.2f, 0f), new Vector3(14f, 1f, 6f), 30f);
            // 斜面が床の上に出ている部分（x=5 付近）へ落とす。
            var motor = CreateMotor(new Vector3(5f, 3f, 0f));
            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);

            var start = motor.transform.position;
            yield return WaitSteps(100);

            var drift = new Vector2(
                motor.transform.position.x - start.x,
                motor.transform.position.z - start.z
            ).magnitude;
            Assert.That(drift, Is.LessThan(0.1f));
            Assert.That(motor.IsGrounded, Is.True);
        }
    }
}
