using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorForceTests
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

        private static float PlanarSpeed(CharacterMotor motor)
        {
            return new Vector2(motor.Velocity.CurrentValue.x, motor.Velocity.CurrentValue.z).magnitude;
        }

        [UnityTest]
        public IEnumerator Impulse_Upward_LaunchesAndLands()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            var startY = motor.transform.position.y;
            motor.AddImpulse(new Vector3(0f, 6.5f, 0f));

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

                if (motor.transform.position.y > startY + 0.3f)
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
        public IEnumerator Impulse_Horizontal_SlidesCharacter()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            var startZ = motor.transform.position.z;
            motor.AddImpulse(new Vector3(0f, 0f, 4f));

            yield return WaitSteps(5);
            var earlySpeed = PlanarSpeed(motor);
            yield return WaitSteps(45);
            var lateSpeed = PlanarSpeed(motor);

            Assert.That(motor.transform.position.z - startZ, Is.GreaterThan(0.3f));
            Assert.That(earlySpeed, Is.GreaterThan(1f));
            Assert.That(lateSpeed, Is.LessThan(earlySpeed));
        }

        [UnityTest]
        public IEnumerator Force_Continuous_Accelerates()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            var speedAt02 = 0f;
            for (var i = 0; i < 50; i++)
            {
                motor.AddForce(new Vector3(0f, 0f, 40f));
                yield return new WaitForFixedUpdate();
                if (i == 9)
                {
                    speedAt02 = PlanarSpeed(motor);
                }
            }

            var speedAt1 = PlanarSpeed(motor);
            Assert.That(speedAt1, Is.GreaterThan(1f));
            Assert.That(speedAt1, Is.GreaterThan(speedAt02));
        }

        [UnityTest]
        public IEnumerator Launch_OverridesFall()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 11f, 0f));

            for (var i = 0; i < 200 && motor.Velocity.CurrentValue.y > -8f; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.Velocity.CurrentValue.y, Is.LessThan(-8f));
            var yAtLaunch = motor.transform.position.y;
            motor.Launch(new Vector3(0f, 5f, 0f));

            yield return WaitSteps(2);
            Assert.That(motor.Velocity.CurrentValue.y, Is.GreaterThan(0f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(yAtLaunch));
        }

        [UnityTest]
        public IEnumerator Explosion_ThrowsOutward()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(1f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            motor.AddExplosionForce(10f, new Vector3(0f, 0f, 0f), 5f);
            yield return WaitSteps(50);

            Assert.That(motor.transform.position.x, Is.GreaterThan(1.3f));
        }
    }
}
