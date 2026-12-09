using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorGroundConstraintTests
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

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            return _world.CreateBox(position, size);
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
            }
        }

        [UnityTest]
        public IEnumerator DisabledConstraint_OnLedge_NoSnapFalls()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            CreateBox(new Vector3(5f, -0.9f, 0f), new Vector3(10f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-2f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.GroundConstraintEnabled = false;
            motor.Move(Vector2.right);
            var minYAfterEdge = float.MaxValue;
            for (var i = 0; i < 200 && motor.transform.position.x < 2f; i++)
            {
                yield return new WaitForFixedUpdate();
                if (motor.transform.position.x > 0.5f)
                {
                    minYAfterEdge = Mathf.Min(minYAfterEdge, motor.transform.position.y);
                }
            }

            Assert.That(motor.transform.position.x, Is.GreaterThan(2f));
            Assert.That(minYAfterEdge, Is.LessThan(0.75f));

            motor.Move(Vector2.zero);
            motor.GroundConstraintEnabled = true;
            yield return WaitSteps(10);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(0.6f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator DisabledConstraint_OnFlatGround_ReportsUngrounded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.GroundConstraintEnabled = false;
            Assert.That(motor.GroundConstraintEnabled, Is.False);
            yield return new WaitForFixedUpdate();
            Assert.That(motor.IsGrounded, Is.False);

            var y = motor.transform.position.y;
            yield return WaitSteps(10);
            Assert.That(motor.transform.position.y, Is.EqualTo(y).Within(0.02f));

            motor.GroundConstraintEnabled = true;
            yield return WaitSteps(2);
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator ForceUnground_DropsForOneStep()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.ForceUnground();
            Assert.That(motor.IsGrounded, Is.False);

            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator ForceUnground_OnPlatform_NoInheritance()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.GetComponent<DotsKinematicBodyProxy>();
            driver.LinearVelocity = new Vector3(2f, 0f, 0f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.ForceUnground();

            for (var i = 0; i < 20; i++)
            {
                yield return new WaitForFixedUpdate();
                var planar = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
                Assert.That(planar, Is.LessThan(0.1f));
            }
        }
    }
}
