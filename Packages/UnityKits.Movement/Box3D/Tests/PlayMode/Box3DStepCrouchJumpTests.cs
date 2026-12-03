using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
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
            for (var i = 0; i < maxSteps && !motor.IsGrounded.CurrentValue; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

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
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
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
            yield return Box3DScene.WaitSteps(40);

            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Step_NoTeleportWhileFalling()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            var motor = CreateMotor(new Vector3(0.3f, 2f, 0f));
            motor.Move(Vector2.right);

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

            motor.Move(Vector2.zero);
            yield return Box3DScene.WaitSteps(40);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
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
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Move(Vector2.right);
            var stayedGrounded = true;
            for (var i = 0; i < 80; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded.CurrentValue)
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
                if (!motor.IsGrounded.CurrentValue)
                {
                    wentAirborne = true;
                }

                if (wentAirborne && motor.IsGrounded.CurrentValue)
                {
                    landed = true;
                    break;
                }
            }

            Assert.That(wentAirborne, Is.True);
            Assert.That(landed, Is.True);

            yield return Box3DScene.WaitSteps(15);

            Assert.That(motor.transform.position.y, Is.EqualTo(0.4f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Crouch_LowersCapsuleAndKeepsFeet()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            motor.Crouch();
            yield return new WaitForFixedUpdate();

            Assert.That(CrouchOf(motor).IsCrouched.CurrentValue, Is.True);
            Assert.That(CrouchOf(motor).IsCrouched.CurrentValue, Is.True);
            Assert.That(capsule.height, Is.EqualTo(1.25f).Within(0.01f));
            var feetAfter = motor.transform.position.y - capsule.height / 2f;
            Assert.That(feetAfter, Is.EqualTo(feetBefore).Within(0.05f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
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

            motor.UnCrouch();
            yield return Box3DScene.WaitSteps(2);
            Assert.That(CrouchOf(motor).IsCrouched.CurrentValue, Is.True);

            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(80);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(5.5f));

            motor.UnCrouch();
            yield return new WaitForFixedUpdate();
            Assert.That(CrouchOf(motor).IsCrouched.CurrentValue, Is.False);
            Assert.That(motor.GetComponent<CapsuleCollider>().height, Is.EqualTo(2f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator Box3D_Jump_FromGround_RisesAndLands()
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

            Assert.That(maxY, Is.LessThan(2.25f));
            Assert.That(maxY, Is.GreaterThan(2f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_IdleOnWalkableSlope_DoesNotDrift()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateBox(new Vector3(2.5f, -1.2f, 0f), new Vector3(14f, 1f, 6f), 30f);
            var motor = CreateMotor(new Vector3(5f, 3f, 0f));
            yield return Box3DScene.WaitSteps(20);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            var start = motor.transform.position;
            yield return Box3DScene.WaitSteps(100);

            var drift = new Vector2(motor.transform.position.x - start.x, motor.transform.position.z - start.z).magnitude;
            Assert.That(drift, Is.LessThan(0.1f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Motor_StopsByFrictionOnly()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.up);
            yield return Box3DScene.WaitSteps(30);

            motor.Move(Vector2.zero);
            yield return new WaitForFixedUpdate();
            var firstStepSpeed = new Vector2(motor.Velocity.CurrentValue.x, motor.Velocity.CurrentValue.z).magnitude;
            Assert.That(firstStepSpeed, Is.EqualTo(4.26f).Within(0.07f));

            var previous = float.MaxValue;
            for (var i = 0; i < 5; i++)
            {
                yield return new WaitForFixedUpdate();
                var speed = new Vector2(motor.Velocity.CurrentValue.x, motor.Velocity.CurrentValue.z).magnitude;
                Assert.That(speed, Is.LessThan(previous));
                previous = speed;
            }

            yield return Box3DScene.WaitSteps(95);
            var finalSpeed = new Vector2(motor.Velocity.CurrentValue.x, motor.Velocity.CurrentValue.z).magnitude;
            Assert.That(finalSpeed, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator PresenceHeight_UpdatesImmediatelyOnCrouch()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var lower = CreateMotor(new Vector3(0f, 1f, 0f));
            var upper = CreateMotor(new Vector3(0f, 4f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(lower.IsGrounded.CurrentValue, Is.True);

            Assert.That(upper.TryGetHeightAboveGround(10f, out var heightBefore), Is.True);
            Assert.That(heightBefore, Is.GreaterThan(0.7f));
            Assert.That(heightBefore, Is.LessThan(1.3f));

            lower.Crouch();
            yield return new WaitForFixedUpdate();
            Assert.That(CrouchOf(lower).IsCrouched.CurrentValue, Is.True);

            Assert.That(upper.TryGetHeightAboveGround(10f, out var heightAfter), Is.True);
            Assert.That(heightAfter - heightBefore, Is.GreaterThan(0.5f));
        }
    }
}
