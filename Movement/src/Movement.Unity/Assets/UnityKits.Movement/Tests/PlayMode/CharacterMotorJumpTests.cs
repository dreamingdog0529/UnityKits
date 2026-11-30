using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorJumpTests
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

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return obj;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            return obj.AddComponent<CharacterMotor>();
        }

        // 設定を変えたモーターは、非アクティブなうちに用意してから有効化する
        // （Awake が設定を読むため）。
        private CharacterMotor CreateMotor(Vector3 position, System.Action<MotorSettings> configure)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.transform.position = position;
            obj.SetActive(false);
            var motor = obj.AddComponent<CharacterMotor>();
            configure(motor.Settings);
            obj.SetActive(true);
            return motor;
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static IEnumerator WaitUntilGrounded(CharacterMotor motor, int maxSteps)
        {
            for (var i = 0; i < maxSteps && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        [UnityTest]
        public IEnumerator Jump_FromGround_RisesAndLands()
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
        public IEnumerator Jump_TwiceInAir_ThirdJumpDoesNothing()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            motor.Jump();
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.False);

            motor.Jump();
            yield return new WaitForFixedUpdate();
            var afterSecond = motor.Velocity.y;
            Assert.That(afterSecond, Is.GreaterThan(6f));

            motor.Jump();
            yield return new WaitForFixedUpdate();
            var afterThird = motor.Velocity.y;
            Assert.That(afterThird, Is.LessThan(afterSecond - 0.1f));
        }

        [UnityTest]
        public IEnumerator Jump_WalkOffLedge_KeepsBothCharges()
        {
            // 床は x が -5 から 0 まで。右へ歩くと落ちる。
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            motor.Move(Vector2.right);
            for (var i = 0; i < 100 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.False);
            motor.Move(Vector2.zero);

            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));

            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator StopJumping_CutsTheRise()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 30f));
            var held = CreateMotor(new Vector3(-5f, 1f, 0f));
            var released = CreateMotor(new Vector3(5f, 1f, 0f));
            yield return WaitUntilGrounded(held, 50);
            yield return WaitUntilGrounded(released, 50);

            held.Jump();
            released.Jump();
            yield return WaitSteps(2);
            released.StopJumping();

            var apexHeld = 0f;
            var apexReleased = 0f;
            for (var i = 0; i < 90; i++)
            {
                yield return new WaitForFixedUpdate();
                apexHeld = Mathf.Max(apexHeld, held.transform.position.y);
                apexReleased = Mathf.Max(apexReleased, released.transform.position.y);
            }

            Assert.That(apexReleased, Is.LessThan(apexHeld - 0.3f));
        }

        [UnityTest]
        public IEnumerator Jump_IntoCeiling_StopsRise()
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
        public IEnumerator Jump_ReleaseBeforeFirstStep_CutsPendingImpulse()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            motor.StopJumping();
            yield return new WaitForFixedUpdate();

            // 予約の適用時点で離していた場合も、上昇は半分に弱まる。
            Assert.That(motor.Velocity.y, Is.EqualTo(3.25f).Within(0.35f));
        }

        [UnityTest]
        public IEnumerator Jump_ReleaseAfterFirstStep_KeepsAscendingUnGrounded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Jump();
            yield return new WaitForFixedUpdate();
            motor.StopJumping();
            Assert.That(motor.Velocity.y, Is.EqualTo(3.15f).Within(0.4f));

            // 上昇中は、探査の届く範囲に床があっても接地扱いにならない。
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(motor.Velocity.y, Is.GreaterThan(0f));
        }

        [UnityTest]
        public IEnumerator Jump_TwiceBeforeStep_ConsumesOnlyOneCharge()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Jump();
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));

            // 2回目の消費が残っているので、空中でもう1回跳べる。
            yield return WaitSteps(10);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6.2f));
        }

        private static IEnumerator WalkOffLedge(CharacterMotor motor)
        {
            motor.Move(Vector2.right);
            for (var i = 0; i < 100 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            motor.Move(Vector2.zero);
        }

        [UnityTest]
        public IEnumerator Coyote_WalkOffLedge_GroundJumpExpires()
        {
            // 床は x が -5 から 0 まで。右へ歩くと落ちる。
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.CoyoteTime = 0.1f;
            });
            yield return WaitUntilGrounded(motor, 50);
            yield return WalkOffLedge(motor);
            Assert.That(motor.IsGrounded, Is.False);

            // コヨーテの窓（0.1秒）を過ぎてから押す。地上ジャンプは失効している。
            yield return WaitSteps(13);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.LessThan(0f));
        }

        [UnityTest]
        public IEnumerator Coyote_ZeroTime_KeepsGroundJump()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.CoyoteTime = 0f;
            });
            yield return WaitUntilGrounded(motor, 50);
            yield return WalkOffLedge(motor);
            Assert.That(motor.IsGrounded, Is.False);

            yield return WaitSteps(13);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator Coyote_JumpWithinWindow_StillWorks()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.CoyoteTime = 0.3f;
            });
            yield return WaitUntilGrounded(motor, 50);
            yield return WalkOffLedge(motor);
            Assert.That(motor.IsGrounded, Is.False);

            // 窓の中（0.1秒以内）で押せば、地上ジャンプがまだ使える。
            yield return WaitSteps(3);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.y, Is.GreaterThan(6f));
        }

        [UnityTest]
        public IEnumerator JumpBuffer_PressBeforeLanding_JumpsOnLand()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.JumpBufferTime = 0.2f;
            });
            yield return WaitUntilGrounded(motor, 50);

            motor.Jump();
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.False);

            // 落下して床へ近づいたところで押す（着地の約0.1秒前）。
            // 探査が接地を拾う高さ（中心で約1.3）より上で、まだ空中にいる間に押す。
            var pressed = false;
            var pressedWhileAirborne = false;
            for (var i = 0; i < 200 && !pressed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (motor.Velocity.y < -3f && motor.transform.position.y < 1.6f)
                {
                    pressedWhileAirborne = !motor.IsGrounded;
                    motor.Jump();
                    pressed = true;
                }
            }

            Assert.That(pressed, Is.True);
            Assert.That(pressedWhileAirborne, Is.True);

            // 着地の直後に、バッファされたジャンプで再び跳ぶ。
            var jumpedAgain = false;
            for (var i = 0; i < 30 && !jumpedAgain; i++)
            {
                yield return new WaitForFixedUpdate();
                jumpedAgain = !motor.IsGrounded && motor.Velocity.y > 3f;
            }

            Assert.That(jumpedAgain, Is.True);
        }

        [UnityTest]
        public IEnumerator JumpBuffer_ZeroBeforeLanding_DoesNothing()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.JumpBufferTime = 0f;
            });
            yield return WaitUntilGrounded(motor, 50);

            motor.Jump();
            yield return WaitSteps(5);

            var pressed = false;
            var pressedWhileAirborne = false;
            for (var i = 0; i < 200 && !pressed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (motor.Velocity.y < -3f && motor.transform.position.y < 1.6f)
                {
                    pressedWhileAirborne = !motor.IsGrounded;
                    motor.Jump();
                    pressed = true;
                }
            }

            Assert.That(pressed, Is.True);
            Assert.That(pressedWhileAirborne, Is.True);

            yield return WaitUntilGrounded(motor, 50);
            yield return WaitSteps(10);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.Velocity.y, Is.LessThanOrEqualTo(0f));
        }
    }
}
