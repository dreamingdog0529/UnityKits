using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorCrouchTests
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

        private static CrouchAbility CrouchOf(CharacterMotor motor)
        {
            return motor.GetAbility<CrouchAbility>();
        }

        private static IEnumerator WaitSteps(int count)
        {
            for (var i = 0; i < count; i++)
            {
                yield return new WaitForFixedUpdate();
            }
        }

        // 下面が 1.5 の高さにある梁。立ったまま（高さ2）では通れず、
        // しゃがむ（高さ1.25）と通れる。
        private void CreateLintel()
        {
            CreateBox(new Vector3(3f, 2f, 0f), new Vector3(4f, 1f, 12f));
        }

        [UnityTest]
        public IEnumerator Crouch_LowersCapsuleAndKeepsFeet()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            motor.Crouch();
            yield return new WaitForFixedUpdate();

            Assert.That(CrouchOf(motor).IsCrouched, Is.True);
            Assert.That(CrouchOf(motor).IsCrouchedState.CurrentValue, Is.True);
            Assert.That(capsule.height, Is.EqualTo(1.25f).Within(0.01f));
            var feetAfter = motor.transform.position.y - capsule.height / 2f;
            Assert.That(feetAfter, Is.EqualTo(feetBefore).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }

        [UnityTest]
        public IEnumerator Crouch_CapsSpeed()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Crouch();
            yield return new WaitForFixedUpdate();
            motor.Move(Vector2.up);
            yield return WaitSteps(50);

            var planar = new Vector2(motor.Velocity.x, motor.Velocity.z).magnitude;
            Assert.That(planar, Is.EqualTo(3f).Within(0.5f));
        }

        [UnityTest]
        public IEnumerator Crouch_PassesUnderLintel()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateLintel();
            var standing = CreateMotor(new Vector3(0f, 1f, -3f));
            var crouched = CreateMotor(new Vector3(0f, 1f, 3f));
            yield return WaitSteps(3);

            crouched.Crouch();
            yield return new WaitForFixedUpdate();
            standing.Move(Vector2.right);
            crouched.Move(Vector2.right);
            yield return WaitSteps(150);

            // 立ったままでは梁の手前で止まり、しゃがんだ方は下を通り抜ける。
            Assert.That(standing.transform.position.x, Is.LessThan(1f));
            Assert.That(crouched.transform.position.x, Is.GreaterThan(5.5f));
        }

        [UnityTest]
        public IEnumerator UnCrouch_BlockedByCeiling()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateLintel();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.Crouch();
            yield return new WaitForFixedUpdate();
            motor.Move(Vector2.right);
            yield return WaitSteps(50);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(1f));
            Assert.That(motor.transform.position.x, Is.LessThan(5f));

            // 梁の下では立ち上がれない。
            motor.UnCrouch();
            yield return WaitSteps(2);
            Assert.That(CrouchOf(motor).IsCrouched, Is.True);

            // 梁の外へ出れば立ち上がれる。
            motor.Move(Vector2.right);
            yield return WaitSteps(80);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(5.5f));

            motor.UnCrouch();
            yield return new WaitForFixedUpdate();
            Assert.That(CrouchOf(motor).IsCrouched, Is.False);
            Assert.That(motor.GetComponent<CapsuleCollider>().height, Is.EqualTo(2f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator RemoveCrouchAbility_WhileCrouched_RestoresStandingHeight()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.Crouch();
            yield return new WaitForFixedUpdate();
            var crouch = CrouchOf(motor);
            Assert.That(crouch.IsCrouched, Is.True);

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            Assert.That(motor.RemoveAbility(crouch), Is.True);

            // 取り外した時点で立ち姿勢の高さへ戻る。
            Assert.That(capsule.height, Is.EqualTo(2f).Within(0.01f));
            Assert.That(motor.GetAbility<CrouchAbility>(), Is.Null);

            // 足元は動かず、接地も保たれる。
            yield return WaitSteps(2);
            var feetAfter = motor.transform.position.y - capsule.height / 2f;
            Assert.That(feetAfter, Is.EqualTo(feetBefore).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }
    }
}
