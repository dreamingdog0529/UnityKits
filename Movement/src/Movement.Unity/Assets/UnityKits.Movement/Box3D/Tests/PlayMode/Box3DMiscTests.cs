using System.Collections;
using System.Collections.Generic;
using Box3D;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using Box3DWorld = Box3D.Hybrid.Box3DWorld;

namespace UnityKits.Movement.Box3D.Tests
{
    // PhysX 側のテレポート・着地・力のシナリオの移植と、Box3D 固有の
    // 2件（鏡の無いトリガー、生 API だけの面）を検証する。
    public sealed class Box3DMiscTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();
        private Body _rawBody;
        private bool _hasRawBody;

        [TearDown]
        public void TearDown()
        {
            // 生 API で作った剛体は、主張が失敗しても確実に片付ける。
            if (_hasRawBody)
            {
                _rawBody.Destroy();
                _hasRawBody = false;
            }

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

        private static IEnumerator WaitUntilGrounded(CharacterMotor motor, int maxSteps)
        {
            for (var i = 0; i < maxSteps && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        private static float PlanarSpeed(CharacterMotor motor)
        {
            return new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
        }

        [UnityTest]
        public IEnumerator Box3D_Teleport_OntoFloor_GroundsImmediately()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            yield return Box3DScene.WaitSteps(5);
            Assert.That(motor.IsGrounded, Is.False);

            motor.Teleport(new Vector3(0f, 1.1f, 0f));
            yield return new WaitForFixedUpdate();
            Assert.That(motor.IsGrounded, Is.True);

            yield return Box3DScene.WaitSteps(20);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.y, Is.EqualTo(1f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Box3D_Teleport_DoesNotEmitLanded()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            var count = 0;
            var subscription = motor.Landed.Subscribe(_ => count++);

            motor.Teleport(new Vector3(0f, 1f, 0f));
            yield return Box3DScene.WaitSteps(20);

            subscription.Dispose();
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(count, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator Box3D_Landed_FiresOnceWithFallSpeed()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            // 足元が床から3m上になる位置に置く。
            var motor = CreateMotor(new Vector3(0f, 4f, 0f));
            var landings = new List<LandingInfo>();
            var subscription = motor.Landed.Subscribe(info => landings.Add(info));

            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = motor.IsGrounded;
            }

            yield return Box3DScene.WaitSteps(20);
            subscription.Dispose();

            Assert.That(landed, Is.True);
            Assert.That(landings.Count, Is.EqualTo(1));
            Assert.That(landings[0].FallSpeed, Is.InRange(4f, 12f));
            Assert.That(landings[0].Ground.Found, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Impulse_Upward_LaunchesAndLands()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);
            Assert.That(motor.IsGrounded, Is.True);

            var startY = motor.transform.position.y;
            motor.AddImpulse(new Vector3(0f, 6.5f, 0f));

            var leftGround = false;
            var rose = false;
            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                if (!motor.IsGrounded)
                {
                    leftGround = true;
                }

                if (motor.transform.position.y > startY + 0.3f)
                {
                    rose = true;
                }

                landed = leftGround && motor.IsGrounded;
            }

            Assert.That(leftGround, Is.True);
            Assert.That(rose, Is.True);
            Assert.That(landed, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_Launch_OverridesFall()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 11f, 0f));

            for (var i = 0; i < 200 && motor.Velocity.y > -8f; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.Velocity.y, Is.LessThan(-8f));
            var yAtLaunch = motor.transform.position.y;
            motor.Launch(new Vector3(0f, 5f, 0f));

            yield return Box3DScene.WaitSteps(2);
            Assert.That(motor.Velocity.y, Is.GreaterThan(0f));
            Assert.That(motor.transform.position.y, Is.GreaterThan(yAtLaunch));
        }

        [UnityTest]
        public IEnumerator Box3D_Force_Continuous_Accelerates()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitUntilGrounded(motor, 50);

            // 1秒間、毎ステップ力をかけ続ける。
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
        public IEnumerator Box3D_UnmirroredTrigger_DoesNotBlock()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            // 鏡の無い Unity トリガー。Box3D 側には存在しないため通り抜ける。
            var trigger = new GameObject("Trigger");
            _created.Add(trigger);
            trigger.transform.position = new Vector3(2.5f, 1f, 0f);
            var triggerCollider = trigger.AddComponent<BoxCollider>();
            triggerCollider.size = new Vector3(2f, 2f, 2f);
            triggerCollider.isTrigger = true;

            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            motor.Move(Vector2.right);

            yield return Box3DScene.WaitSteps(60);

            Assert.That(motor.transform.position.x, Is.GreaterThan(3.5f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Box3D_PureBox3DSurface_GroundsWithNullCollider()
        {
            // 生 API だけで作った床。GameObject も Unity コライダーも無い。
            var world = Box3DWorld.Instance.World;
            var def = BodyDef.Default;
            def.Position = new Vector3(0f, -0.5f, 0f);
            var body = world.CreateBody(def);
            _rawBody = body;
            _hasRawBody = true;
            var hull = BoxHull.Create(20f, 0.5f, 20f);
            body.CreateHullShape(ShapeDef.Default, in hull);

            var motor = CreateMotor(new Vector3(0f, 3f, 0f));
            var landings = new List<LandingInfo>();
            var subscription = motor.Landed.Subscribe(info => landings.Add(info));

            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = motor.IsGrounded;
            }

            yield return Box3DScene.WaitSteps(20);
            subscription.Dispose();

            Assert.That(landed, Is.True);
            Assert.That(landings.Count, Is.EqualTo(1));
            Assert.That(motor.Ground.Found, Is.True);
            Assert.That(motor.Ground.Collider, Is.Null);
        }
    }
}
