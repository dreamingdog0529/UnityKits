using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.Movement.R3.Tests
{
    public sealed class CharacterMotorR3ExtensionsTests
    {
        private readonly List<GameObject> _created = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in _created)
            {
                UnityEngine.Object.DestroyImmediate(obj);
            }

            _created.Clear();
        }

        private CharacterMotor CreateMotor()
        {
            var obj = new GameObject("Motor");
            _created.Add(obj);
            var motor = obj.AddComponent<CharacterMotor>();
            typeof(CharacterMotor)
                .GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(motor, null);
            return motor;
        }

        [Test]
        public void NullMotor_ThrowsArgumentNullException()
        {
            CharacterMotor motor = null;
            Assert.Throws<ArgumentNullException>(() => motor.ObserveIsGrounded());
            Assert.Throws<ArgumentNullException>(() => motor.ObserveIsCrouching());
            Assert.Throws<ArgumentNullException>(() => motor.ObserveRemainingJumps());
            Assert.Throws<ArgumentNullException>(() => motor.ObserveLanded());
            Assert.Throws<ArgumentNullException>(() => motor.ObserveContacts());
        }

        [Test]
        public void ObserveIsGrounded_ReplayCurrentTrue_EmitsCurrentImmediately()
        {
            var motor = CreateMotor();
            var values = new List<bool>();
            using var sub = motor.ObserveIsGrounded(replayCurrent: true).Subscribe(v => values.Add(v));
            Assert.That(values, Is.EqualTo(new[] { motor.IsGrounded }));
        }

        [Test]
        public void ObserveIsGrounded_ReplayCurrentFalse_DoesNotEmitImmediately()
        {
            var motor = CreateMotor();
            var values = new List<bool>();
            using var sub = motor.ObserveIsGrounded(replayCurrent: false).Subscribe(v => values.Add(v));
            Assert.That(values, Is.Empty);
        }

        [Test]
        public void ObserveIsCrouching_ReplayCurrentTrue_EmitsCurrentImmediately()
        {
            var motor = CreateMotor();
            var values = new List<bool>();
            using var sub = motor.ObserveIsCrouching(replayCurrent: true).Subscribe(v => values.Add(v));
            Assert.That(values, Is.EqualTo(new[] { motor.IsCrouching }));
        }

        [Test]
        public void ObserveIsCrouching_ReceivesChangesAndStopsAfterDispose()
        {
            var motor = CreateMotor();
            var step = typeof(CharacterMotor).GetMethod("Step", BindingFlags.Instance | BindingFlags.NonPublic);
            var values = new List<bool>();
            var sub = motor.ObserveIsCrouching(replayCurrent: true).Subscribe(v => values.Add(v));
            Assert.That(values, Is.EqualTo(new[] { false }));

            motor.SetCrouching(true);
            step?.Invoke(motor, new object[] { 0.02f });
            Assert.That(values, Is.EqualTo(new[] { false, true }));

            sub.Dispose();
            motor.SetCrouching(false);
            step?.Invoke(motor, new object[] { 0.02f });
            Assert.That(values, Is.EqualTo(new[] { false, true }));
        }

        [Test]
        public void ObserveRemainingJumps_ReplayCurrentTrue_EmitsCurrentImmediately()
        {
            var motor = CreateMotor();
            var values = new List<int>();
            using var sub = motor.ObserveRemainingJumps(replayCurrent: true).Subscribe(v => values.Add(v));
            Assert.That(values, Is.EqualTo(new[] { motor.RemainingJumps }));
        }
    }
}
