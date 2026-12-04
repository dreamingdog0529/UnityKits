using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorGroundConstraintTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [RequireComponent(typeof(Rigidbody))]
        private sealed class PlatformDriver : MonoBehaviour
        {
            public Vector3 LinearVelocity;

            private Rigidbody _body;

            private void Awake()
            {
                _body = GetComponent<Rigidbody>();
            }

            private void FixedUpdate()
            {
                if (LinearVelocity != Vector3.zero)
                {
                    _body.MovePosition(_body.position + LinearVelocity * UnityEngine.Time.fixedDeltaTime);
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

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return obj;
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
            var driver = platform.AddComponent<PlatformDriver>();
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
