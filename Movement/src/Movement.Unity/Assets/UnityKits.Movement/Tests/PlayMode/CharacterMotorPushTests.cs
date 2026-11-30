using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPushTests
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

        private void CreateFloor()
        {
            var obj = new GameObject("Floor");
            _created.Add(obj);
            obj.transform.position = new Vector3(0f, -0.5f, 0f);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = new Vector3(30f, 1f, 10f);
        }

        private GameObject CreateDynamicBox(Vector3 position, float mass)
        {
            var obj = new GameObject("Box");
            _created.Add(obj);
            obj.transform.position = position;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Rigidbody>();
            body.mass = mass;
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
        public IEnumerator Push_LightBox_MovesIt()
        {
            CreateFloor();
            var box = CreateDynamicBox(new Vector3(1.5f, 0.5f, 0f), 0.25f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Move(Vector2.right);
            yield return WaitSteps(50);

            Assert.That(box.transform.position.x, Is.GreaterThan(2.3f));
        }

        [UnityTest]
        public IEnumerator Push_HeavyBox_MovesItLittle()
        {
            CreateFloor();
            var box = CreateDynamicBox(new Vector3(1.5f, 0.5f, 0f), 10f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Move(Vector2.right);
            yield return WaitSteps(50);

            Assert.That(box.transform.position.x, Is.GreaterThan(1.5f));
            Assert.That(box.transform.position.x, Is.LessThan(2.1f));
        }

        [UnityTest]
        public IEnumerator Push_Character_MovesOtherCharacter()
        {
            CreateFloor();
            var pusher = CreateMotor(new Vector3(0f, 1f, 0f));
            var pushed = CreateMotor(new Vector3(1.5f, 1f, 0f));
            yield return WaitSteps(3);

            pusher.Move(Vector2.right);
            yield return WaitSteps(50);

            Assert.That(pushed.transform.position.x, Is.GreaterThan(1.9f));
        }

        [UnityTest]
        public IEnumerator Standing_OnDynamicSlab_PushesItDown()
        {
            var slab = new GameObject("Slab");
            _created.Add(slab);
            var collider = slab.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, -0.5f, 0f);
            collider.size = new Vector3(4f, 1f, 4f);
            var body = slab.AddComponent<Rigidbody>();
            body.mass = 1f;
            body.useGravity = false;

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(25);

            // 質量1のキャラクターの荷重（質量×重力）で、重力の無い板が下へ加速する。
            Assert.That(slab.transform.position.y, Is.LessThan(-0.6f));
            Assert.That(motor.IsGrounded, Is.True);

        }

        [UnityTest]
        public IEnumerator StepUp_RejectedAttempt_DoesNotPushBoxOnRaisedPath()
        {
            CreateFloor();
            // 0.45 の段差と、その上の棚に載った軽い箱。
            // 箱は持ち上げた姿勢のカプセルだけが触れる高さにあり、
            // 段差の試行が棄却される限り、本来の移動では触れない。
            var step = new GameObject("Step");
            _created.Add(step);
            step.transform.position = new Vector3(3.5f, 0.225f, 0f);
            var stepCollider = step.AddComponent<BoxCollider>();
            stepCollider.size = new Vector3(5f, 0.45f, 4f);
            var shelf = new GameObject("Shelf");
            _created.Add(shelf);
            shelf.transform.position = new Vector3(1.3f, 1.32f, 0f);
            var shelfCollider = shelf.AddComponent<BoxCollider>();
            shelfCollider.size = new Vector3(0.7f, 0.06f, 0.7f);
            var box = new GameObject("RaisedBox");
            _created.Add(box);
            box.transform.position = new Vector3(1.3f, 1.6f, 0f);
            var boxCollider = box.AddComponent<BoxCollider>();
            boxCollider.size = new Vector3(0.5f, 0.5f, 0.5f);
            var boxBody = box.AddComponent<Rigidbody>();
            boxBody.mass = 0.25f;

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            motor.Move(Vector2.right);
            yield return WaitSteps(40);

            Assert.That(box.transform.position.x, Is.EqualTo(1.3f).Within(0.1f));
        }
    }
}
