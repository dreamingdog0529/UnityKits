using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorPushTests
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

        private void CreateFloor()
        {
            _world.CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f), name: "Floor");
        }

        private DotsDynamicBodyProxy CreateDynamicBox(Vector3 position, float mass)
        {
            return _world.CreateDynamicBox(position, Vector3.one, mass, name: "Box");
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
        public IEnumerator Push_LightBox_MovesIt()
        {
            CreateFloor();
            var box = CreateDynamicBox(new Vector3(1.5f, 0.5f, 0f), 0.25f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Move(Vector2.right);
            yield return WaitSteps(50);

            Assert.That(box.Position.x, Is.GreaterThan(2.3f));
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

            Assert.That(box.Position.x, Is.GreaterThan(1.5f));
            Assert.That(box.Position.x, Is.LessThan(2.1f));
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
            var slab = _world.CreateDynamicBox(
                Vector3.zero,
                new Vector3(4f, 1f, 4f),
                1f,
                useGravity: false,
                center: new Vector3(0f, -0.5f, 0f),
                name: "Slab"
            );

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            yield return WaitSteps(25);

            Assert.That(slab.Position.y, Is.LessThan(-0.6f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator StepUp_RejectedAttempt_DoesNotPushBoxOnRaisedPath()
        {
            CreateFloor();
            _world.CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f), name: "Step");
            _world.CreateBox(new Vector3(1.3f, 1.32f, 0f), new Vector3(0.7f, 0.06f, 0.7f), name: "Shelf");
            var box = _world.CreateDynamicBox(
                new Vector3(1.3f, 1.6f, 0f),
                new Vector3(0.5f, 0.5f, 0.5f),
                0.25f,
                name: "RaisedBox"
            );

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            motor.Move(Vector2.right);
            yield return WaitSteps(40);

            Assert.That(box.Position.x, Is.EqualTo(1.3f).Within(0.1f));
        }
    }
}
