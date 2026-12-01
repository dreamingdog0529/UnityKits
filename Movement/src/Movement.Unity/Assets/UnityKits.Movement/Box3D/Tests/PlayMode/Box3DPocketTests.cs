using System.Collections;
using System.Collections.Generic;
using Box3D.Hybrid;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Box3D.Tests
{
    // 段差以下の縁が進路の両脇から食い込む「くぼみ」の再現。
    // M4U の Debug_MovementScene で見つかった、傾いた2つの箱（Cube_25 / Cube_31）
    // の間に挟まって横へ抜けられなくなるケースを、実シーンの傾きと配置で再現する。
    public sealed class Box3DPocketTests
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

        private GameObject CreateTiltedBox(Vector3 position, Vector3 euler, Vector3 size)
        {
            var obj = new GameObject("TiltedBox");
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(euler);
            obj.transform.localScale = size;
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            obj.AddComponent<Box3DBoxShape>();
            _created.Add(obj);
            return obj;
        }

        private void CreateGround()
        {
            var obj = new GameObject("Ground");
            obj.transform.position = new Vector3(11.79f, -0.25f, 0.5f);
            obj.transform.localScale = new Vector3(30f, 0.5f, 30f);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = Vector3.one;
            var body = obj.AddComponent<Box3DBody>();
            body.BodyType = Box3DBodyType.Static;
            obj.AddComponent<Box3DBoxShape>();
            _created.Add(obj);
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            var motor = Box3DScene.CreateMotor(position);
            _created.Add(motor.gameObject);
            return motor;
        }

        private void BuildPocket(bool tilted)
        {
            CreateGround();
            var euler25 = tilted ? new Vector3(0f, 334.45f, 8.17f) : Vector3.zero;
            var euler31 = tilted ? new Vector3(357.15f, 284.63f, 1.36f) : Vector3.zero;
            CreateTiltedBox(new Vector3(10.99f, 0.11f, 0.53f), euler25, new Vector3(1f, 0.4f, 1f));
            CreateTiltedBox(new Vector3(12.68f, 0.12f, 0.62f), euler31, new Vector3(1f, 0.5f, 1f));
        }

        private static IEnumerator Settle(CharacterMotor motor)
        {
            motor.Move(Vector2.zero);
            yield return Box3DScene.WaitSteps(40);
            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.transform.position.x, Is.EqualTo(11.79f).Within(0.05f));
            Assert.That(motor.transform.position.z, Is.EqualTo(1.05f).Within(0.05f));
        }

        [UnityTest]
        public IEnumerator Pocket_SlideBetweenTiltedBoxes_EscapesSouth()
        {
            BuildPocket(tilted: true);
            var motor = CreateMotor(new Vector3(11.79f, 1f, 1.05f));
            yield return Settle(motor);

            motor.Move(new Vector2(0f, -1f));
            yield return Box3DScene.WaitSteps(150);

            Assert.That(
                motor.transform.position.z,
                Is.LessThan(-0.5f),
                "両脇の縁が段差以下なら、挟まっても横へ抜けられること"
            );
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Pocket_ClimbOverTiltedBoxes_EscapesEast()
        {
            BuildPocket(tilted: true);
            var motor = CreateMotor(new Vector3(11.79f, 1f, 1.05f));
            yield return Settle(motor);

            motor.Move(Vector2.right);
            yield return Box3DScene.WaitSteps(150);

            Assert.That(motor.transform.position.x, Is.GreaterThan(14f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Pocket_SlideBetweenUntiltedBoxes_EscapesSouth()
        {
            BuildPocket(tilted: false);
            var motor = CreateMotor(new Vector3(11.79f, 1f, 1.05f));
            yield return Settle(motor);

            motor.Move(new Vector2(0f, -1f));
            yield return Box3DScene.WaitSteps(150);

            Assert.That(motor.transform.position.z, Is.LessThan(-0.5f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Pocket_SlideBetweenTiltedBoxes_EscapesNorth()
        {
            BuildPocket(tilted: true);
            var motor = CreateMotor(new Vector3(11.79f, 1f, 1.05f));
            yield return Settle(motor);

            motor.Move(Vector2.up);
            yield return Box3DScene.WaitSteps(150);

            Assert.That(
                motor.transform.position.z,
                Is.GreaterThan(2.6f),
                "南へ抜けられるなら、北へも同じく抜けられること"
            );
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Pocket_ClimbOverTiltedBoxes_EscapesWest()
        {
            BuildPocket(tilted: true);
            var motor = CreateMotor(new Vector3(11.79f, 1f, 1.05f));
            yield return Settle(motor);

            motor.Move(Vector2.left);
            yield return Box3DScene.WaitSteps(150);

            Assert.That(
                motor.transform.position.x,
                Is.LessThan(9.6f),
                "東の縁を越えられるなら、西の縁も越えられること"
            );
            Assert.That(motor.IsGrounded, Is.True);
        }
    }
}
