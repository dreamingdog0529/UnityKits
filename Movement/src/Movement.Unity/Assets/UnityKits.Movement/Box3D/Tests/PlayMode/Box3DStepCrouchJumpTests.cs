using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
    // PhysX 側の CharacterMotorStepTests / CharacterMotorCrouchTests /
    // CharacterMotorJumpTests / CharacterMotorTests の段差・しゃがみ・
    // ジャンプのシナリオを鏡のある形状に置き換えた移植。主張は原典とそろえる。
    public sealed class Box3DStepCrouchJumpTests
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

        private GameObject CreateBox(Vector3 position, Vector3 size, float zRotationDegrees = 0f)
        {
            var box = Box3DScene.CreateMirroredBox(position, size, zRotationDegrees);
            _created.Add(box);
            return box;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        private static CrouchAbility CrouchOf(CharacterMotor motor)
        {
            return motor.GetAbility<CrouchAbility>();
        }

        private static IEnumerator WaitUntilGrounded(CharacterMotor motor, int maxSteps)
        {
            for (var i = 0; i < maxSteps && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        // 下面が 1.5 の高さにある梁。立ったまま（高さ2）では通れず、
        // しゃがむ（高さ1.25）と通れる。
        private void CreateLintel()
        {
            CreateBox(new Vector3(3f, 2f, 0f), new Vector3(4f, 1f, 12f));
        }

        [UnityTest]
        public IEnumerator Box3D_Step_ClimbsPointFourFive()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(1.5f));
            Assert.That(motor.transform.position.y, Is.EqualTo(1.45f).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Step_BlocksAboveOffset()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(1.5f, 0.3f, 0f), new Vector3(1f, 0.6f, 4f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.LessThan(0.8f));
            // 接地判定は落下中にも先行して立つため、着地が落ち着くまで待つ。
            // 角に引っかかってから滑り落ちる場合もあるので、少し長めに取る。
            yield return Box3DScene.WaitSteps(40);

            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Step_NoTeleportWhileFalling()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            var motor = CreateMotor(new Vector3(0.3f, 2f, 0f));
            motor.Move(Vector2.right);

            // 落下中に段差登りが発動すると、1ステップで段差の高さぶん跳ね上がる。
            // 角に触れながらの漸進的な移動（1ステップで最大でも移動量ぶん）と
            // 区別するため、単一ステップの上昇量を見る。
            var previousY = motor.transform.position.y;
            var maxStepRise = 0f;
            for (var i = 0; i < 90; i++)
            {
                yield return new WaitForFixedUpdate();
                var y = motor.transform.position.y;
                maxStepRise = Mathf.Max(maxStepRise, y - previousY);
                previousY = y;
            }

            Assert.That(maxStepRise, Is.LessThanOrEqualTo(0.1f));

            // 最終的には基部か天面のどちらかで接地して静止する。
            motor.Move(Vector2.zero);
            yield return Box3DScene.WaitSteps(40);
            Assert.That(motor.IsGrounded, Is.True);
            var restY = motor.transform.position.y;
            Assert.That(restY, Is.EqualTo(1f).Within(0.06f).Or.EqualTo(1.44f).Within(0.06f));
        }

        [UnityTest]
        public IEnumerator Box3D_StepDown_SnapsDownSmallDrop()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            CreateBox(new Vector3(5f, -0.9f, 0f), new Vector3(10f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Move(Vector2.right);
            var stayedGrounded = true;
            for (var i = 0; i < 80; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded)
                {
                    stayedGrounded = false;
                }
            }

            Assert.That(stayedGrounded, Is.True);
            Assert.That(motor.transform.position.x, Is.GreaterThan(2f));
            Assert.That(motor.transform.position.y, Is.EqualTo(0.6f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_StepDown_BecomesAirborneAboveOffset()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            CreateBox(new Vector3(5f, -1.1f, 0f), new Vector3(10f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            motor.Move(Vector2.right);
            var wentAirborne = false;
            var landed = false;
            for (var i = 0; i < 120; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded)
                {
                    wentAirborne = true;
                }

                if (wentAirborne && motor.IsGrounded)
                {
                    landed = true;
                    break;
                }
            }

            Assert.That(wentAirborne, Is.True);
            Assert.That(landed, Is.True);

            // 接地判定は落下中にも先行して立つため、着地が落ち着くまで待つ。
            yield return Box3DScene.WaitSteps(15);

            Assert.That(motor.transform.position.y, Is.EqualTo(0.4f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Crouch_LowersCapsuleAndKeepsFeet()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            motor.Crouch();
            yield return new WaitForFixedUpdate();

            Assert.That(CrouchOf(motor).IsCrouched, Is.True);
            Assert.That(CrouchOf(motor).IsCrouchedState.CurrentValue, Is.True);
            Assert.That(capsule.height, Is.EqualTo(1.25f).Within(0.01f));
            var feetAfter = motor.transform.position.y - capsule.height / 2f;
            Assert.That(feetAfter, Is.EqualTo(feetBefore).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Crouch_PassesUnderLintel()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateLintel();
            var standing = CreateMotor(new Vector3(0f, 1f, -3f));
            var crouched = CreateMotor(new Vector3(0f, 1f, 3f));
            yield return Box3DScene.WaitSteps(3);

            crouched.Crouch();
            yield return new WaitForFixedUpdate();
            standing.Move(Vector2.right);
            crouched.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(150);

            // 立ったままでは梁の手前で止まり、しゃがんだ方は下を通り抜ける。
            Assert.That(standing.transform.position.x, Is.LessThan(1f));
            Assert.That(crouched.transform.position.x, Is.GreaterThan(5.5f));
        }

        [UnityTest]
        public IEnumerator Box3D_UnCrouch_BlockedByCeiling()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateLintel();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            motor.Crouch();
            yield return new WaitForFixedUpdate();
            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(1f));
            Assert.That(motor.transform.position.x, Is.LessThan(5f));

            // 梁の下では立ち上がれない。
            motor.UnCrouch();
            yield return Box3DScene.WaitSteps(2);
            Assert.That(CrouchOf(motor).IsCrouched, Is.True);

            // 梁の外へ出れば立ち上がれる。
            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(80);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(5.5f));

            motor.UnCrouch();
            yield return new WaitForFixedUpdate();
            Assert.That(CrouchOf(motor).IsCrouched, Is.False);
            Assert.That(motor.GetComponent<CapsuleCollider>().height, Is.EqualTo(2f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator Box3D_Jump_FromGround_RisesAndLands()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();

            var leftGround = false;
            var rose = false;
            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded)
                {
                    leftGround = true;
                }

                if (motor.transform.position.y > 1.3f)
                {
                    rose = true;
                }

                landed = leftGround && motor.IsGrounded;
            }

            Assert.That(leftGround, Is.True);
            Assert.That(rose, Is.True);
            Assert.That(landed, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Jump_IntoCeiling_StopsRise()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(0f, 3.7f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            motor.Jump();

            var maxY = 0f;
            for (var i = 0; i < 120; i++)
            {
                yield return new WaitForFixedUpdate();
                maxY = Mathf.Max(maxY, motor.transform.position.y);
            }

            // 天井の底は 3.2。カプセル中心は 2.2 を少し超える程度で止まる。
            Assert.That(maxY, Is.LessThan(2.25f));
            Assert.That(maxY, Is.GreaterThan(2f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_IdleOnWalkableSlope_DoesNotDrift()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            // 30度の斜面（歩ける範囲）。+X へ向かって上がる。
            CreateBox(new Vector3(2.5f, -1.2f, 0f), new Vector3(14f, 1f, 6f), 30f);
            // 斜面が床の上に出ている部分（x=5 付近）へ落とす。
            var motor = CreateMotor(new Vector3(5f, 3f, 0f));
            yield return Box3DScene.WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);

            var start = motor.transform.position;
            yield return Box3DScene.WaitSteps(100);

            var drift = new Vector2(
                motor.transform.position.x - start.x,
                motor.transform.position.z - start.z
            ).magnitude;
            Assert.That(drift, Is.LessThan(0.1f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_StopsByFrictionOnly()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.up);
            yield return Box3DScene.WaitSteps(30);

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

            yield return Box3DScene.WaitSteps(95);
            var finalSpeed = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(finalSpeed, Is.LessThan(0.1f));
        }
    }
}
