using System;
using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityKits.Input.Tests;

namespace UnityKits.Input.R3.Tests
{
    public sealed class InputObservableExtensionsTests : InputTestFixture
    {
        [Test]
        public void ButtonAndValueObservables_EmitEventsAndCompleteOnServiceDispose()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            var move = service.GetValue<Vector2>(master.Player.Move);
            service.SwitchMap(master.Player);

            var buttonStarted = 0;
            var buttonPerformed = 0;
            var buttonCanceled = 0;
            var buttonCompleted = false;
            var valueStarted = new List<Vector2>();
            var valuePerformed = new List<Vector2>();
            var valueCanceled = 0;
            var valueCompleted = false;

            using var s1 = jump.OnStartedAsObservable().Subscribe(_ => buttonStarted++);
            using var s2 = jump.OnPerformedAsObservable().Subscribe(_ => buttonPerformed++, _ => buttonCompleted = true);
            using var s3 = jump.OnCanceledAsObservable().Subscribe(_ => buttonCanceled++);
            using var s4 = move.OnStartedAsObservable().Subscribe(v => valueStarted.Add(v));
            using var s5 = move.OnPerformedAsObservable().Subscribe(v => valuePerformed.Add(v), _ => valueCompleted = true);
            using var s6 = move.OnCanceledAsObservable().Subscribe(_ => valueCanceled++);

            Press(keyboard.spaceKey);
            Release(keyboard.spaceKey);
            Press(keyboard.wKey);
            Release(keyboard.wKey);

            Assert.That(buttonStarted, Is.EqualTo(1));
            Assert.That(buttonPerformed, Is.EqualTo(1));
            Assert.That(buttonCanceled, Is.EqualTo(1));
            Assert.That(valueStarted, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(valuePerformed[valuePerformed.Count - 1], Is.EqualTo(Vector2.up));
            Assert.That(valueCanceled, Is.EqualTo(1));
            Assert.That(buttonCompleted, Is.False);
            Assert.That(valueCompleted, Is.False);

            service.Dispose();
            Assert.That(buttonCompleted, Is.True);
            Assert.That(valueCompleted, Is.True);
        }

        [Test]
        public void ServiceAndBindingsObservables_EmitOnChangesAndCompleteOnDispose()
        {
            var master = new TestInputMaster();
            var service = new InputService(master.Asset);

            var mapsChanged = 0;
            var mapsCompleted = false;
            var bindingsChanged = 0;
            var bindingsCompleted = false;

            using var mapsSub = service.OnActiveMapsChangedAsObservable().Subscribe(_ => mapsChanged++, _ => mapsCompleted = true);
            using var bindingsSub = service.Bindings.OnBindingsChangedAsObservable().Subscribe(_ => bindingsChanged++, _ => bindingsCompleted = true);

            service.SwitchMap(master.Player);
            service.Bindings.ResetAll();

            Assert.That(mapsChanged, Is.EqualTo(1));
            Assert.That(bindingsChanged, Is.EqualTo(1));
            Assert.That(mapsCompleted, Is.False);
            Assert.That(bindingsCompleted, Is.False);

            service.Dispose();
            Assert.That(mapsCompleted, Is.True);
            Assert.That(bindingsCompleted, Is.True);
        }

        [Test]
        public void Observables_WhenSubscribedAfterDispose_CompleteImmediately()
        {
            var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.Dispose();

            var buttonCompleted = false;
            var mapsCompleted = false;
            var bindingsCompleted = false;

            using var s1 = jump.OnPerformedAsObservable().Subscribe(_ => { }, _ => buttonCompleted = true);
            using var s2 = service.OnActiveMapsChangedAsObservable().Subscribe(_ => { }, _ => mapsCompleted = true);
            using var s3 = service.Bindings.OnBindingsChangedAsObservable().Subscribe(_ => { }, _ => bindingsCompleted = true);

            Assert.That(buttonCompleted, Is.True);
            Assert.That(mapsCompleted, Is.True);
            Assert.That(bindingsCompleted, Is.True);
        }

        [Test]
        public void Observables_InvalidHandlesOrNullArguments_Throw()
        {
            InputButton defaultButton = default;
            InputValue<Vector2> defaultValue = default;

            Assert.Throws<InvalidOperationException>(() => defaultButton.OnStartedAsObservable());
            Assert.Throws<InvalidOperationException>(() => defaultButton.OnPerformedAsObservable());
            Assert.Throws<InvalidOperationException>(() => defaultButton.OnCanceledAsObservable());
            Assert.Throws<InvalidOperationException>(() => defaultValue.OnStartedAsObservable());
            Assert.Throws<InvalidOperationException>(() => defaultValue.OnPerformedAsObservable());
            Assert.Throws<InvalidOperationException>(() => defaultValue.OnCanceledAsObservable());
            Assert.Throws<ArgumentNullException>(() => InputObservableExtensions.OnActiveMapsChangedAsObservable(null!));
            Assert.Throws<ArgumentNullException>(() => InputObservableExtensions.OnBindingsChangedAsObservable(null!));
        }
    }
}
