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
            for (var i = 0; i < maxSteps && !motor.IsGrounded.CurrentValue; i++)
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Jump();

            var leftGround = false;
            var rose = false;
            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded.CurrentValue)
                {
                    leftGround = true;
                }

                if (motor.transform.position.y > 1.3f)
                {
                    rose = true;
                }

                landed = leftGround && motor.IsGrounded.CurrentValue;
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            motor.Jump();
            yield return new WaitForFixedUpdate();
            var afterSecond = motor.Velocity.CurrentValue.y;
            Assert.That(afterSecond, Is.GreaterThan(6f));

            motor.Jump();
            yield return new WaitForFixedUpdate();
            var afterThird = motor.Velocity.CurrentValue.y;
            Assert.That(afterThird, Is.LessThan(afterSecond - 0.1f));
        }

        [UnityTest]
        public IEnumerator Jump_WalkOffLedge_KeepsBothCharges()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            motor.Move(Vector2.right);
            for (var i = 0; i < 100 && motor.IsGrounded.CurrentValue; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            motor.Move(Vector2.zero);

            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6f));

            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6f));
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

            Assert.That(maxY, Is.LessThan(2.25f));
            Assert.That(maxY, Is.GreaterThan(2f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Jump_ReleaseBeforeFirstStep_CutsPendingImpulse()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Jump();
            motor.StopJumping();
            yield return new WaitForFixedUpdate();

            Assert.That(motor.Velocity.CurrentValue.y, Is.EqualTo(3.25f).Within(0.35f));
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
            Assert.That(motor.Velocity.CurrentValue.y, Is.EqualTo(3.15f).Within(0.4f));

            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(0f));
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
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6f));

            yield return WaitSteps(10);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6.2f));
        }

        private static IEnumerator WalkOffLedge(CharacterMotor motor)
        {
            motor.Move(Vector2.right);
            for (var i = 0; i < 100 && motor.IsGrounded.CurrentValue; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            motor.Move(Vector2.zero);
        }

        [UnityTest]
        public IEnumerator Coyote_WalkOffLedge_GroundJumpExpires()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.CoyoteTime = 0.1f;
            });
            yield return WaitUntilGrounded(motor, 50);
            yield return WalkOffLedge(motor);
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            yield return WaitSteps(13);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.LessThan(0f));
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            yield return WaitSteps(13);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6f));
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            yield return WaitSteps(3);
            motor.Jump();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(6f));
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            var pressed = false;
            var pressedWhileAirborne = false;
            for (var i = 0; i < 200 && !pressed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (motor.Velocity.CurrentValue.y < -3f && motor.transform.position.y < 1.6f)
                {
                    pressedWhileAirborne = !motor.IsGrounded.CurrentValue;
                    motor.Jump();
                    pressed = true;
                }
            }

            Assert.That(pressed, Is.True);
            Assert.That(pressedWhileAirborne, Is.True);

            var jumpedAgain = false;
            for (var i = 0; i < 30 && !jumpedAgain; i++)
            {
                yield return new WaitForFixedUpdate();
                jumpedAgain = !motor.IsGrounded.CurrentValue && motor.Velocity.CurrentValue.y > 3f;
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
                if (motor.Velocity.CurrentValue.y < -3f && motor.transform.position.y < 1.6f)
                {
                    pressedWhileAirborne = !motor.IsGrounded.CurrentValue;
                    motor.Jump();
                    pressed = true;
                }
            }

            Assert.That(pressed, Is.True);
            Assert.That(pressedWhileAirborne, Is.True);

            yield return WaitUntilGrounded(motor, 50);
            yield return WaitSteps(10);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
            Assert.That(motor.Velocity.CurrentValue.y, Is.LessThanOrEqualTo(0f));
        }

        [UnityTest]
        public IEnumerator BufferedJump_ReleaseBeforeFiring_DoesNotCutJump()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f), s =>
            {
                s.Jump.MaxJumps = 1;
                s.Jump.JumpBufferTime = 0.3f;
            });
            yield return WaitUntilGrounded(motor, 50);

            motor.Jump();
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            var pressed = false;
            for (var i = 0; i < 200 && !pressed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (motor.Velocity.CurrentValue.y < -3f && motor.transform.position.y < 1.6f)
                {
                    motor.Jump();
                    motor.StopJumping();
                    pressed = true;
                }
            }

            Assert.That(pressed, Is.True);

            var firedFull = false;
            for (var i = 0; i < 30 && !firedFull; i++)
            {
                yield return new WaitForFixedUpdate();
                firedFull = !motor.IsGrounded.CurrentValue && motor.Velocity.CurrentValue.y > 6f;
            }

            Assert.That(firedFull, Is.True);

            motor.StopJumping();
            yield return new WaitForFixedUpdate();
            Assert.That(motor.Velocity.CurrentValue.y, Is.LessThan(5f));
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(1f));
        }
    }
}
