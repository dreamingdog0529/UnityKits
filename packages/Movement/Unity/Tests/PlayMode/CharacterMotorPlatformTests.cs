using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPlatformTests
    {
        private DotsPhysicsTestWorld _world;

        [SetUp]
        public void SetUp()
        {
            _world = new DotsPhysicsTestWorld();
        }

        [TearDown]
        public void TearDown()
        {
            _world?.Dispose();
            _world = null;
        }

        private GameObject CreatePlatform(Vector3 colliderCenter, Vector3 size)
        {
            return _world.CreateKinematicBox(Vector3.zero, size, colliderCenter, "Platform").gameObject;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            return _world.CreateMotor(position);
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator Platform_TranslationCarriesCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(1f, 0f, 0f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(50);

            Assert.That(motor.transform.position.x, Is.EqualTo(1f).Within(0.2f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Platform_YawCarriesAndRotatesCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.YawRateDegrees = 30f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(50);

            var position = motor.transform.position;
            Assert.That(position.x, Is.EqualTo(1.73f).Within(0.2f));
            Assert.That(position.z, Is.EqualTo(-1f).Within(0.2f));
            Assert.That(motor.IsGrounded, Is.True);

            var yaw = motor.transform.eulerAngles.y;
            Assert.That(yaw, Is.EqualTo(30f).Within(6f));
        }

        [UnityTest]
        public IEnumerator Platform_JumpOffInheritsTangentialVelocity()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.YawRateDegrees = 90f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            yield return WaitSteps(3);

            Assert.That(motor.IsGrounded, Is.False);
            var planar = new Vector3(motor.Velocity.x, 0f, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.EqualTo(3.14f).Within(0.7f));
            Assert.That(motor.Velocity.z, Is.LessThan(-2f));
        }

        [UnityTest]
        public IEnumerator Platform_InheritedMomentum_PersistsWithoutInput()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.YawRateDegrees = 90f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            yield return WaitSteps(15);

            Assert.That(motor.IsGrounded, Is.False);
            var planar = new Vector3(motor.Velocity.x, 0f, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.GreaterThan(2.6f));
        }

        [UnityTest]
        public IEnumerator Platform_CarryIntoWall_StopsAtWall()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(2f, 0f, 0f);
            _world.CreateBox(new Vector3(3.25f, 1f, 0f), new Vector3(0.5f, 4f, 6f), name: "Wall");
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(100);

            Assert.That(motor.transform.position.x, Is.GreaterThan(2.2f));
            Assert.That(motor.transform.position.x, Is.LessThan(2.65f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Platform_CarryUpIntoCeiling_StopsAtCeiling()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(0f, 1f, 0f);
            _world.CreateBox(new Vector3(0f, 3.7f, 0f), new Vector3(10f, 1f, 10f), name: "Ceiling");
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            yield return WaitSteps(80);

            Assert.That(motor.transform.position.y, Is.LessThan(2.4f));
        }

        [UnityTest]
        public IEnumerator Platform_YawCarryIntoWall_StopsAtWall()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.YawRateDegrees = 30f;
            _world.CreateBox(new Vector3(1.2f, 1.5f, -2.35f), new Vector3(2.6f, 4f, 0.5f), name: "Wall");
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(180);

            Assert.That(motor.transform.position.z, Is.GreaterThan(-1.85f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Platform_CombinedMotion_JumpOffInheritsPointVelocity()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(2f, 0f, 0f);
            driver.YawRateDegrees = 180f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);

            var radius = motor.transform.position - platform.transform.position;
            motor.Jump();
            yield return WaitSteps(3);

            var expected = new Vector3(2f, 0f, 0f) + Vector3.Cross(new Vector3(0f, Mathf.PI, 0f), radius);
            var planar = new Vector3(motor.Velocity.x, 0f, motor.Velocity.z);
            Assert.That(planar.magnitude, Is.EqualTo(expected.magnitude).Within(0.6f));
            Assert.That(planar.magnitude, Is.GreaterThan(4f));
        }

        [UnityTest]
        public IEnumerator Platform_FollowRotationFalse_DoesNotRotateCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.YawRateDegrees = 90f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            motor.Settings.Platform.FollowRotation = false;
            yield return WaitSteps(3);
            var initialYaw = motor.Rotation.eulerAngles.y;

            yield return WaitSteps(25);

            Assert.That(Mathf.DeltaAngle(initialYaw, motor.Rotation.eulerAngles.y), Is.EqualTo(0f).Within(1f));
        }

        [UnityTest]
        public IEnumerator Platform_InheritVelocityOnLeaveFalse_DoesNotInheritSpeed()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(4f, 0f, 0f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Settings.Platform.InheritVelocityOnLeave = false;
            yield return WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Jump();
            yield return WaitSteps(5);

            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(Mathf.Abs(motor.Velocity.x), Is.LessThan(0.5f));
        }
    }
}
