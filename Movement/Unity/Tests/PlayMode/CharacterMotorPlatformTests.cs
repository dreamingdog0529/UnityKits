using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPlatformTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [RequireComponent(typeof(Rigidbody))]
        private sealed class PlatformDriver : MonoBehaviour
        {
            public Vector3 LinearVelocity;
            public float YawRateDegrees;

            private Rigidbody _body;

            private void Awake()
            {
                _body = GetComponent<Rigidbody>();
            }

            private void FixedUpdate()
            {
                var dt = UnityEngine.Time.fixedDeltaTime;
                if (LinearVelocity != Vector3.zero)
                {
                    _body.MovePosition(_body.position + LinearVelocity * dt);
                }

                if (YawRateDegrees != 0f)
                {
                    _body.MoveRotation(_body.rotation * Quaternion.Euler(0f, YawRateDegrees * dt, 0f));
                }
            }
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                Object.Destroy(obj);
            }

            _created.Clear();
        }

        private GameObject CreatePlatform(Vector3 colliderCenter, Vector3 size)
        {
            var obj = new GameObject("Platform");
            _created.Add(obj);
            var body = obj.AddComponent<Rigidbody>();
            body.isKinematic = true;
            var collider = obj.AddComponent<BoxCollider>();
            collider.center = colliderCenter;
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

        [UnityTest]
        public IEnumerator Platform_TranslationCarriesCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
            driver.LinearVelocity = new Vector3(2f, 0f, 0f);
            var wall = new GameObject("Wall");
            _created.Add(wall);
            wall.transform.position = new Vector3(3.25f, 1f, 0f);
            var wallCollider = wall.AddComponent<BoxCollider>();
            wallCollider.size = new Vector3(0.5f, 4f, 6f);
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
            var driver = platform.AddComponent<PlatformDriver>();
            driver.LinearVelocity = new Vector3(0f, 1f, 0f);
            var ceiling = new GameObject("Ceiling");
            _created.Add(ceiling);
            ceiling.transform.position = new Vector3(0f, 3.7f, 0f);
            var ceilingCollider = ceiling.AddComponent<BoxCollider>();
            ceilingCollider.size = new Vector3(10f, 1f, 10f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            yield return WaitSteps(80);

            Assert.That(motor.transform.position.y, Is.LessThan(2.4f));
        }

        [UnityTest]
        public IEnumerator Platform_YawCarryIntoWall_StopsAtWall()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            var driver = platform.AddComponent<PlatformDriver>();
            driver.YawRateDegrees = 30f;
            var wall = new GameObject("Wall");
            _created.Add(wall);
            wall.transform.position = new Vector3(1.2f, 1.5f, -2.35f);
            var wallCollider = wall.AddComponent<BoxCollider>();
            wallCollider.size = new Vector3(2.6f, 4f, 0.5f);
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
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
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
            var driver = platform.AddComponent<PlatformDriver>();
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
