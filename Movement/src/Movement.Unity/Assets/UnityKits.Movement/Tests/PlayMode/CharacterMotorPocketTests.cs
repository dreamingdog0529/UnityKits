using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    // Box3D 側の Box3DPocketTests と同じ「くぼみ」シナリオの PhysX 版。
    // 段差以下の縁が進路の両脇から食い込む配置で、挟まっても抜けられることを見る。
    public sealed class CharacterMotorPocketTests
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

        private GameObject CreateTiltedBox(Vector3 position, Vector3 euler, Vector3 size)
        {
            var obj = new GameObject("TiltedBox");
            _created.Add(obj);
            obj.transform.position = position;
            obj.transform.rotation = Quaternion.Euler(euler);
            var collider = obj.AddComponent<BoxCollider>();
            collider.size = size;
            return obj;
        }

        private void BuildPocket(bool tilted)
        {
            CreateTiltedBox(
                new Vector3(11.79f, -0.25f, 0.5f),
                Vector3.zero,
                new Vector3(30f, 0.5f, 30f)
            );
            var euler25 = tilted ? new Vector3(0f, 334.45f, 8.17f) : Vector3.zero;
            var euler31 = tilted ? new Vector3(357.15f, 284.63f, 1.36f) : Vector3.zero;
            CreateTiltedBox(new Vector3(10.99f, 0.11f, 0.53f), euler25, new Vector3(1f, 0.4f, 1f));
            CreateTiltedBox(new Vector3(12.68f, 0.12f, 0.62f), euler31, new Vector3(1f, 0.5f, 1f));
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

        private static IEnumerator Settle(CharacterMotor motor)
        {
            motor.Move(Vector2.zero);
            yield return WaitSteps(40);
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
            yield return WaitSteps(150);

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
            yield return WaitSteps(150);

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
            yield return WaitSteps(150);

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
            yield return WaitSteps(150);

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
            yield return WaitSteps(150);

            Assert.That(
                motor.transform.position.x,
                Is.LessThan(9.6f),
                "東の縁を越えられるなら、西の縁も越えられること"
            );
            Assert.That(motor.IsGrounded, Is.True);
        }
    }
}
