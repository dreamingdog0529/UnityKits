using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorRootMotionTests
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

        [Test]
        public void RootMotion_YawExtractionIgnoresPitchAndRoll()
        {
            Assert.That(RootMotionDriver.ExtractYawDegrees(Quaternion.Euler(0f, 25f, 0f)), Is.EqualTo(25f).Within(0.1f));
            Assert.That(RootMotionDriver.ExtractYawDegrees(Quaternion.Euler(0f, -40f, 0f)), Is.EqualTo(-40f).Within(0.1f));

            var mixed = Quaternion.Euler(30f, 10f, 20f);
            var yaw = RootMotionDriver.ExtractYawDegrees(mixed);
            Assert.That(yaw, Is.EqualTo(10f).Within(3f));
            mixed.ToAngleAxis(out var fullAngle, out _);
            Assert.That(Mathf.Abs(yaw - fullAngle), Is.GreaterThan(10f));
        }

        [UnityTest]
        public IEnumerator RootMotion_MovesWithoutInput()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            for (var i = 0; i < 10; i++)
            {
                motor.ApplyRootMotion(new Vector3(0f, 0f, 0.1f), 0f);
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.transform.position.z, Is.EqualTo(1f).Within(0.2f));
            var planar = new Vector2(motor.Velocity.CurrentValue.x, motor.Velocity.CurrentValue.z).magnitude;
            Assert.That(planar, Is.LessThan(0.1f));
        }

        [UnityTest]
        public IEnumerator RootMotion_SlidesAtWall()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateBox(new Vector3(0f, 1f, 2.5f), new Vector3(20f, 3f, 1f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            for (var i = 0; i < 30; i++)
            {
                motor.ApplyRootMotion(new Vector3(0f, 0f, 0.1f), 0f);
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.transform.position.z, Is.LessThan(1.6f));
            Assert.That(motor.transform.position.z, Is.GreaterThan(1f));
        }

        [UnityTest]
        public IEnumerator RootMotion_YawRotates()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.ApplyRootMotion(Vector3.zero, 45f);
            yield return new WaitForFixedUpdate();

            Assert.That(motor.transform.eulerAngles.y, Is.EqualTo(45f).Within(1f));
        }

        [UnityTest]
        public IEnumerator RootMotion_DriverForwards()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            var driverObj = new GameObject("Driver");
            _created.Add(driverObj);
            var driver = driverObj.AddComponent<RootMotionDriver>();
            driver.Motor = motor;
            driver.Animator = driverObj.AddComponent<Animator>();

            driver.ForwardDelta(new Vector3(0f, 0f, 0.5f), 0f);
            yield return new WaitForFixedUpdate();

            Assert.That(motor.transform.position.z, Is.EqualTo(0.5f).Within(0.1f));
        }
    }
}
