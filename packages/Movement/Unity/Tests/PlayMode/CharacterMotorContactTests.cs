using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityKits.Movement.Tests
{
    public sealed class CharacterMotorContactTests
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

        private GameObject CreateBox(string name, Vector3 position, Vector3 size)
        {
            return _world.CreateBox(position, size, name: name);
        }

        private CharacterMotor CreateMotor(Vector3 position)
        {
            return _world.CreateMotor(position);
        }

        [UnityTest]
        public IEnumerator ContactChanged_WallApproachAndLeave_EmitsEnterStayExit()
        {
            CreateBox("Floor", new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            var wall = CreateBox("Wall", new Vector3(2f, 1f, 0f), new Vector3(1f, 4f, 6f));
            var motor = CreateMotor(new Vector3(0f, 1f, 0f));

            var phases = new List<ContactPhase>();
            Action<MotorContact> handler = contact =>
            {
                if (contact.GameObject == wall)
                {
                    phases.Add(contact.Phase);
                }
            };
            motor.ContactChanged += handler;

            motor.Move(Vector2.right);
            for (var i = 0; i < 40; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            motor.Move(Vector2.left);
            for (var i = 0; i < 20; i++)
            {
                yield return new WaitForFixedUpdate();
            }

            motor.ContactChanged -= handler;

            Assert.That(phases.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(phases[0], Is.EqualTo(ContactPhase.Enter));
            Assert.That(phases, Has.Member(ContactPhase.Stay));
            Assert.That(phases[phases.Count - 1], Is.EqualTo(ContactPhase.Exit));
        }
    }
}
