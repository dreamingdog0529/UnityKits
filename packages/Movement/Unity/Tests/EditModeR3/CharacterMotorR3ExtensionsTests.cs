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
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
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

        private static void InvokeSetGrounded(CharacterMotor motor, bool grounded)
        {
            typeof(CharacterMotor)
                .GetMethod("SetGrounded", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(motor, new object[] { grounded, false });
        }

        private static void InvokeRaiseRemainingJumpsChanged(CharacterMotor motor)
        {
            typeof(CharacterMotor)
                .GetMethod("RaiseRemainingJumpsChanged", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(motor, null);
        }

        private static void InvokeRaiseLanded(CharacterMotor motor, LandingInfo info)
        {
            typeof(CharacterMotor)
                .GetMethod("RaiseLanded", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.Invoke(motor, new object[] { info });
        }

        private static Delegate GetEventBackingDelegate(CharacterMotor motor, string eventName)
        {
            return typeof(CharacterMotor)
                    .GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.GetValue(motor) as Delegate;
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
        public void ObserveIsGrounded_ReceivesChangesStopsAfterDisposeAndDoubleDisposeIsSafe()
        {
            var motor = CreateMotor();
            var values = new List<bool>();
            var sub = motor.ObserveIsGrounded(replayCurrent: false).Subscribe(v => values.Add(v));

            InvokeSetGrounded(motor, true);
            Assert.That(values, Is.EqualTo(new[] { true }));

            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());

            InvokeSetGrounded(motor, false);
            Assert.That(values, Is.EqualTo(new[] { true }));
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
            Assert.DoesNotThrow(() => sub.Dispose());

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

        [Test]
        public void ObserveRemainingJumps_ReceivesChangesStopsAfterDisposeAndDoubleDisposeIsSafe()
        {
            var motor = CreateMotor();
            var values = new List<int>();
            var sub = motor.ObserveRemainingJumps(replayCurrent: false).Subscribe(v => values.Add(v));

            InvokeRaiseRemainingJumpsChanged(motor);
            Assert.That(values, Is.EqualTo(new[] { motor.RemainingJumps }));

            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());

            InvokeRaiseRemainingJumpsChanged(motor);
            Assert.That(values.Count, Is.EqualTo(1));
        }

        [Test]
        public void ObserveLanded_ReceivesEventsStopsAfterDisposeAndDoubleDisposeIsSafe()
        {
            var motor = CreateMotor();
            var received = new List<LandingInfo>();
            var sub = motor.ObserveLanded().Subscribe(v => received.Add(v));

            var expected = new LandingInfo(7.5f, default);
            InvokeRaiseLanded(motor, expected);
            Assert.That(received, Is.EqualTo(new[] { expected }));

            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());

            InvokeRaiseLanded(motor, new LandingInfo(3.0f, default));
            Assert.That(received.Count, Is.EqualTo(1));
        }

        [Test]
        public void ObserveContacts_ReceivesEventsStopsAfterDisposeAndDoubleDisposeIsSafe()
        {
            var motor = CreateMotor();
            var received = new List<MotorContact>();
            var sub = motor.ObserveContacts().Subscribe(v => received.Add(v));

            var expected = new MotorContact(ContactPhase.Enter, motor.gameObject, Vector3.one, Vector3.up);
            var handler = GetEventBackingDelegate(motor, nameof(CharacterMotor.ContactChanged)) as Action<MotorContact>;
            Assert.That(handler, Is.Not.Null);
            handler(expected);
            Assert.That(received, Is.EqualTo(new[] { expected }));

            sub.Dispose();
            Assert.DoesNotThrow(() => sub.Dispose());
            Assert.That(GetEventBackingDelegate(motor, nameof(CharacterMotor.ContactChanged)), Is.Null);
        }

        [Test]
        public void Dispose_AfterMotorDestroyed_UnsubscribesEventHandlerSafely()
        {
            var motor = CreateMotor();
            var sub = motor.ObserveIsGrounded(replayCurrent: false).Subscribe(_ => { });
            Assert.That(GetEventBackingDelegate(motor, nameof(CharacterMotor.GroundedChanged)), Is.Not.Null);

            UnityEngine.Object.DestroyImmediate(motor.gameObject);

            Assert.DoesNotThrow(() => sub.Dispose());
            Assert.That(GetEventBackingDelegate(motor, nameof(CharacterMotor.GroundedChanged)), Is.Null);
        }
    }
}
