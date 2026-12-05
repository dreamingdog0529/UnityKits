using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorLandingTests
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

        [UnityTest]
        public IEnumerator Landed_FiresOnceWithFallSpeed()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 4f, 0f));
            var landings = new List<LandingInfo>();
            Action<LandingInfo> onLanded = info => landings.Add(info);
            motor.Landed += onLanded;

            var landed = false;
            for (var i = 0; i < 200 && !landed; i++)
            {
                yield return new WaitForFixedUpdate();
                landed = motor.IsGrounded;
            }

            yield return WaitSteps(20);
            motor.Landed -= onLanded;

            Assert.That(landed, Is.True);
            Assert.That(landings.Count, Is.EqualTo(1));
            Assert.That(landings[0].FallSpeed, Is.InRange(4f, 12f));
            Assert.That(landings[0].Ground.Found, Is.True);
        }

        [UnityTest]
        public IEnumerator Landed_DoesNotFireOnSpawn()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));
            var count = 0;
            Action<LandingInfo> onLanded = _ => count++;
            motor.Landed += onLanded;

            yield return WaitSteps(10);
            motor.Landed -= onLanded;

            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(count, Is.EqualTo(0));
        }

        [UnityTest]
        public IEnumerator GroundedChanged_EmitsTransitions()
        {
            CreateBox(new Vector3(-2.5f, -0.5f, 0f), new Vector3(5f, 1f, 20f));
            var motor = CreateMotor(new Vector3(-1f, 1f, 0f));
            yield return WaitSteps(3);
            Assert.That(motor.IsGrounded, Is.True);

            var transitions = new List<bool>();
            Action<bool> onGrounded = v => transitions.Add(v);
            motor.GroundedChanged += onGrounded;

            motor.Move(Vector2.right);
            for (var i = 0; i < 100 && motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            motor.GroundedChanged -= onGrounded;

            Assert.That(motor.IsGrounded, Is.False);
            Assert.That(transitions, Is.EqualTo(new[] { false }));
        }

        [UnityTest]
        public IEnumerator HeightAboveGround_MeasuresFeetToFloor()
        {
            CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));

            Assert.That(motor.TryGetHeightAboveGround(10f, out var height), Is.True);
            Assert.That(height, Is.EqualTo(2f).Within(0.1f));
            Assert.That(motor.TryGetHeightAboveGround(1f, out _), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Ground_TracksGround()
        {
            var floor = CreateBox(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var motor = CreateMotor(new Vector3(0f, 3f, 0f));

            for (var i = 0; i < 200 && !motor.IsGrounded; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            Assert.That(motor.IsGrounded, Is.True);
            Assert.That(motor.Ground.Found, Is.True);
            Assert.That(motor.Ground.GameObject, Is.SameAs(floor));
        }
    }
}
