using System.Collections;
using System.Collections.Generic;
using Box3D.Hybrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
    public sealed class Box3DInteractionTests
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

        private GameObject CreateBox(Vector3 position, Vector3 size)
        {
            var box = Box3DScene.CreateMirroredBox(position, size);
            _created.Add(box);
            return box;
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        private CharacterMotor CreateMotorOnLayer(Vector3 position, int layer)
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            obj.layer = layer;
            obj.transform.position = position;
            return Box3DScene.AddBox3DMotor(obj);
        }

        private GameObject CreatePlatform(Vector3 position, Vector3 size)
        {
            var platform = Box3DScene.CreateMirroredPlatform(position, size);
            _created.Add(platform);
            return platform;
        }

        private GameObject CreateDynamicBox(Vector3 position, Vector3 size, float mass, float gravityScale = 1f)
        {
            var box = Box3DScene.CreateMirroredDynamicBox(position, size, mass, gravityScale);
            _created.Add(box);
            return box;
        }

        [UnityTest]
        public IEnumerator Box3D_Platform_TranslationCarriesCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            platform.GetComponent<Box3DPlatformDriver>().Velocity = new Vector3(1f, 0f, 0f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            yield return Box3DScene.WaitSteps(50);

            Assert.That(motor.transform.position.x, Is.EqualTo(1f).Within(0.2f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Platform_YawCarriesAndRotatesCharacter()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            platform.GetComponent<Box3DPlatformDriver>().YawRateDegrees = 30f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            yield return Box3DScene.WaitSteps(50);

            var position = motor.transform.position;
            Assert.That(position.x, Is.EqualTo(1.73f).Within(0.2f));
            Assert.That(position.z, Is.EqualTo(-1f).Within(0.2f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            var yaw = motor.transform.eulerAngles.y;
            Assert.That(yaw, Is.EqualTo(30f).Within(6f));
        }

        [UnityTest]
        public IEnumerator Box3D_Platform_JumpOffInheritsTangentialVelocity()
        {
            var platform = CreatePlatform(new Vector3(0f, -0.5f, 0f), new Vector3(10f, 1f, 10f));
            platform.GetComponent<Box3DPlatformDriver>().YawRateDegrees = 90f;
            var motor = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return Box3DScene.WaitSteps(5);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.Jump();
            yield return Box3DScene.WaitSteps(3);

            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            var planar = new Vector3(motor.Velocity.CurrentValue.x, 0f, motor.Velocity.CurrentValue.z);
            Assert.That(planar.magnitude, Is.EqualTo(3.14f).Within(0.7f));
            Assert.That(motor.Velocity.CurrentValue.z, Is.LessThan(-2f));
        }

        [UnityTest]
        public IEnumerator Box3D_Push_LightBox_MovesIt()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            var box = CreateDynamicBox(new Vector3(1.5f, 0.5f, 0f), Vector3.one, 0.25f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(box.transform.position.x, Is.GreaterThan(2.3f));
        }

        [UnityTest]
        public IEnumerator Box3D_Push_HeavyBox_MovesItLittle()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            var box = CreateDynamicBox(new Vector3(1.5f, 0.5f, 0f), Vector3.one, 10f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(box.transform.position.x, Is.GreaterThan(1.5f));
            Assert.That(box.transform.position.x, Is.LessThan(2.1f));
        }

        [UnityTest]
        public IEnumerator Box3D_Push_Character_MovesOtherCharacter()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            var pusher = CreateMotor(new Vector3(0f, 1f, 0f));
            var pushed = CreateMotor(new Vector3(1.5f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            pusher.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(pushed.transform.position.x, Is.GreaterThan(1.9f));
        }

        [UnityTest]
        public IEnumerator Box3D_Push_Character_OnExcludedLayer_PassesThrough()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            var pusher = CreateMotorOnLayer(new Vector3(0f, 1f, 0f), 8);
            var pushed = CreateMotorOnLayer(new Vector3(1.5f, 1f, 0f), 8);
            yield return Box3DScene.WaitSteps(3);

            pusher.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(pushed.transform.position.x, Is.EqualTo(1.5f).Within(0.05f));
            Assert.That(pusher.transform.position.x, Is.GreaterThan(2.5f));
        }

        [UnityTest]
        public IEnumerator Box3D_DisabledMotor_DoesNotBlockOtherMotor()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            var walker = CreateMotor(new Vector3(0f, 1f, 0f));
            var stander = CreateMotor(new Vector3(1.5f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);

            stander.gameObject.SetActive(false);
            walker.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(walker.transform.position.x, Is.GreaterThan(2.5f));

            stander.gameObject.SetActive(true);
            yield return Box3DScene.WaitSteps(5);
            Assert.That(stander.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Presence_DoesNotBlockOwnMotor()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(50);

            Assert.That(motor.transform.position.x, Is.GreaterThan(4f));
        }

        [UnityTest]
        public IEnumerator Box3D_StepUp_RejectedAttempt_DoesNotPushBoxOnRaisedPath()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 10f));
            CreateBox(new Vector3(3.5f, 0.225f, 0f), new Vector3(5f, 0.45f, 4f));
            CreateBox(new Vector3(1.3f, 1.32f, 0f), new Vector3(0.7f, 0.06f, 0.7f));
            var box = CreateDynamicBox(new Vector3(1.3f, 1.6f, 0f), new Vector3(0.5f, 0.5f, 0.5f), 0.25f);

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(40);

            Assert.That(box.transform.position.x, Is.EqualTo(1.3f).Within(0.1f));
        }

        [UnityTest]
        public IEnumerator Box3D_Standing_OnDynamicSlab_PushesItDown()
        {
            var slab = CreateDynamicBox(new Vector3(0f, -0.5f, 0f), new Vector3(4f, 1f, 4f), 1f, 0f);
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            yield return Box3DScene.WaitSteps(25);

            Assert.That(slab.transform.position.y, Is.LessThan(-1.1f));
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Ignore_FloorFallsThrough()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.IgnoreCollision(floor.GetComponent<BoxCollider>());
            yield return Box3DScene.WaitSteps(30);

            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            Assert.That(motor.transform.position.y, Is.LessThan(0f));
        }

        [UnityTest]
        public IEnumerator Box3D_Ignore_WallWalkThrough()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var wall = CreateBox(new Vector3(3f, 1f, 0f), new Vector3(1f, 3f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(50);
            Assert.That(motor.transform.position.x, Is.LessThan(2.1f));

            motor.IgnoreCollision(wall.GetComponent<BoxCollider>());
            yield return Box3DScene.WaitSteps(50);
            Assert.That(motor.transform.position.x, Is.GreaterThan(4f));
        }

        [UnityTest]
        public IEnumerator Box3D_Ignore_OtherMotorNoPush()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var a = CreateMotor(new Vector3(0f, 1f, 0f));
            var b = CreateMotor(new Vector3(2f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(a.IsGrounded.CurrentValue, Is.True);
            Assert.That(b.IsGrounded.CurrentValue, Is.True);

            a.IgnoreCollision(b.GetComponent<CapsuleCollider>());
            a.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(50);

            Assert.That(a.transform.position.x, Is.GreaterThan(2.5f));
            Assert.That(Mathf.Abs(b.transform.position.x - 2f), Is.LessThan(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Unignore_RestoresCollision()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var floorCollider = floor.GetComponent<BoxCollider>();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(3);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);

            motor.IgnoreCollision(floorCollider);
            yield return Box3DScene.WaitSteps(10);
            Assert.That(motor.IsGrounded.CurrentValue, Is.False);

            motor.IgnoreCollision(floorCollider, false);
            motor.Teleport(new Vector3(0f, 3f, 0f));
            for (var i = 0; i < 200 && !motor.IsGrounded.CurrentValue; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            yield return Box3DScene.WaitSteps(20);
            Assert.That(motor.IsGrounded.CurrentValue, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Ignore_BeforeMirrorExists_StillApplies()
        {
            var floor = new GameObject("Floor");
            _created.Add(floor);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            floor.transform.localScale = new Vector3(20f, 1f, 20f);
            var floorCollider = floor.AddComponent<BoxCollider>();
            floorCollider.size = Vector3.one;

            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            motor.IgnoreCollision(floorCollider);

            var body = floor.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            floor.AddComponent<Box3DBoxShape>();

            yield return Box3DScene.WaitSteps(90);

            Assert.That(motor.IsGrounded.CurrentValue, Is.False);
            Assert.That(motor.transform.position.y, Is.LessThan(0f));
        }
    }
}
