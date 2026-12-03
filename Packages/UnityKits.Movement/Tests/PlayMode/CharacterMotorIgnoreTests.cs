using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorIgnoreTests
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

        [UnityTest]
        public IEnumerator Ignore_WallWalkThrough()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var wall = CreateBox(new Vector3(3f, 1f, 0f), new Vector3(1f, 3f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return WaitSteps(50);
            Assert.That(motor.transform.position.x, Is.LessThan(2.1f));

            motor.IgnoreCollision(wall.GetComponent<BoxCollider>());
            yield return WaitSteps(50);
            Assert.That(motor.transform.position.x, Is.GreaterThan(4f));
        }

        [UnityTest]
        public IEnumerator Ignore_FloorFallsThrough()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.IgnoreCollision(floor.GetComponent<BoxCollider>());
            yield return WaitSteps(30);

            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            Assert.That(motor.transform.position.y, Is.LessThan(0f));
        }

        [UnityTest]
        public IEnumerator Unignore_RestoresCollision()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var floorCollider = floor.GetComponent<BoxCollider>();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.IgnoreCollision(floorCollider);
            yield return WaitSteps(10);
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            motor.IgnoreCollision(floorCollider, false);
            motor.Teleport(new Vector3(0f, 3f, 0f));
            for (var i = 0; i < 200 && !motor.IsGrounded.CurrentValue; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return WaitSteps(20);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Ignore_OtherMotorNoPush()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var a = CreateMotor(new Vector3(0f, 1f, 0f));
            var b = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(a.IsGrounded.CurrentValue, Is.True);
            Assert.That(b.IsGrounded.CurrentValue, Is.True);

            a.IgnoreCollision(b.GetComponent<CapsuleCollider>());
            a.Move(Vector2.right);
            yield return WaitSteps(50);

            Assert.That(a.transform.position.x, Is.GreaterThan(2.5f));
            Assert.That(Mathf.Abs(b.transform.position.x - 2f), Is.LessThan(0.05f));
        }

        [UnityTest]
        public IEnumerator IsIgnoringCollision_ReportsState()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var floorCollider = floor.GetComponent<BoxCollider>();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            Assert.That(motor.IsIgnoringCollision(floorCollider), Is.False);
            motor.IgnoreCollision(floorCollider);
            Assert.That(motor.IsIgnoringCollision(floorCollider), Is.True);
            motor.IgnoreCollision(floorCollider, false);
            Assert.That(motor.IsIgnoringCollision(floorCollider), Is.False);
            yield return null;
        }
    }
}
