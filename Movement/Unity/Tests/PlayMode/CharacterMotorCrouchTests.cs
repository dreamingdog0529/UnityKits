using System;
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
                UnityEngine.Object.Destroy(obj);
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

            var events = new List<bool>();
            Action<bool> onCrouch = v => events.Add(v);
            motor.CrouchingChanged += onCrouch;

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            motor.SetCrouching(true);
            yield return new WaitForFixedUpdate();
            motor.CrouchingChanged -= onCrouch;

            Assert.That(motor.IsCrouching, Is.True);
            Assert.That(events, Is.EqualTo(new[] { true }));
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

            motor.SetCrouching(true);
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

            crouched.SetCrouching(true);
            yield return new WaitForFixedUpdate();
            standing.Move(Vector2.right);
            crouched.Move(Vector2.right);
            yield return WaitSteps(150);

            Assert.That(standing.transform.position.x, Is.LessThan(1f));
            Assert.That(crouched.transform.position.x, Is.GreaterThan(5.5f));
        }

        [UnityTest]
        public IEnumerator UnCrouch_BlockedByCeiling_AutoStandsWhenClear()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(40f, 1f, 40f));
            CreateLintel();
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);

            motor.SetCrouching(true);
            yield return new WaitForFixedUpdate();
            motor.Move(Vector2.right);
            yield return WaitSteps(50);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(1f));
            Assert.That(motor.transform.position.x, Is.LessThan(5f));

            motor.SetCrouching(false);
            yield return WaitSteps(2);
            Assert.That(motor.IsCrouching, Is.True);

            motor.Move(Vector2.right);
            yield return WaitSteps(80);
            motor.Move(Vector2.zero);
            Assert.That(motor.transform.position.x, Is.GreaterThan(5.5f));

            yield return new WaitForFixedUpdate();
            Assert.That(motor.IsCrouching, Is.False);
            Assert.That(motor.GetComponent<CapsuleCollider>().height, Is.EqualTo(2f).Within(0.01f));
        }

        [UnityTest]
        public IEnumerator DisableCrouchSetting_PreventsAndExitsCrouch()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            motor.SetCrouching(true);
            yield return new WaitForFixedUpdate();
            Assert.That(motor.IsCrouching, Is.True);

            var capsule = motor.GetComponent<CapsuleCollider>();
            var feetBefore = motor.transform.position.y - capsule.height / 2f;

            motor.Settings.Crouch.Enabled = false;
            yield return WaitSteps(2);

            Assert.That(motor.IsCrouching, Is.False);
            Assert.That(capsule.height, Is.EqualTo(2f).Within(0.01f));
            var feetAfter = motor.transform.position.y - capsule.height / 2f;
            Assert.That(feetAfter, Is.EqualTo(feetBefore).Within(0.05f));
            Assert.That(motor.IsGrounded, Is.True);
        }
    }
}
