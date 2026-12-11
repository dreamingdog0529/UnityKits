using System;
using System.Collections.Generic;
using System.Threading;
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
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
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

            using var s1 = jump.ObserveStarted().Subscribe(_ => buttonStarted++);
            using var s2 = jump.ObservePerformed().Subscribe(_ => buttonPerformed++, _ => buttonCompleted = true);
            using var s3 = jump.ObserveCanceled().Subscribe(_ => buttonCanceled++);
            using var s4 = move.ObserveStarted().Subscribe(v => valueStarted.Add(v));
            using var s5 = move.ObservePerformed().Subscribe(v => valuePerformed.Add(v), _ => valueCompleted = true);
            using var s6 = move.ObserveCanceled().Subscribe(_ => valueCanceled++);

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
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);

            var mapsChanged = 0;
            var mapsCompleted = false;
            var bindingsChanged = 0;
            var bindingsCompleted = false;
            var suppressedHistory = new List<bool>();
            var suppressedCompleted = false;
            var rebindingHistory = new List<bool>();
            var rebindingCompleted = false;

            using var mapsSub = service
                .ObserveActiveMapsChanged()
                .Subscribe(_ => mapsChanged++, _ => mapsCompleted = true);
            using var bindingsSub = service
                .Bindings.ObserveBindingsChanged()
                .Subscribe(_ => bindingsChanged++, _ => bindingsCompleted = true);
            using var suppressedSub = service
                .ObserveIsSuppressed(replayCurrent: true)
                .Subscribe(v => suppressedHistory.Add(v), _ => suppressedCompleted = true);
            using var rebindingSub = service
                .Bindings.ObserveIsRebinding(replayCurrent: true)
                .Subscribe(v => rebindingHistory.Add(v), _ => rebindingCompleted = true);

            service.SwitchMap(master.Player);
            using (service.Suppress()) { }
            service.Bindings.ResetAll();

            Assert.That(mapsChanged, Is.EqualTo(3)); // SwitchMap + Suppress + Release
            Assert.That(bindingsChanged, Is.EqualTo(1));
            Assert.That(suppressedHistory, Is.EqualTo(new[] { false, true, false }));
            Assert.That(rebindingHistory, Is.EqualTo(new[] { false }));
            Assert.That(mapsCompleted, Is.False);
            Assert.That(bindingsCompleted, Is.False);
            Assert.That(suppressedCompleted, Is.False);
            Assert.That(rebindingCompleted, Is.False);

            service.Dispose();
            Assert.That(mapsCompleted, Is.True);
            Assert.That(bindingsCompleted, Is.True);
            Assert.That(suppressedCompleted, Is.True);
            Assert.That(rebindingCompleted, Is.True);
        }

        [Test]
        public void Observables_WhenSubscribedAfterDispose_CompleteImmediately()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.Dispose();

            var buttonCompleted = false;
            var mapsCompleted = false;
            var bindingsCompleted = false;
            var suppressedCompleted = false;
            var rebindingCompleted = false;

            using var s1 = jump.ObservePerformed().Subscribe(_ => { }, _ => buttonCompleted = true);
            using var s2 = service.ObserveActiveMapsChanged().Subscribe(_ => { }, _ => mapsCompleted = true);
            using var s3 = service.Bindings.ObserveBindingsChanged().Subscribe(_ => { }, _ => bindingsCompleted = true);
            using var s4 = service.ObserveIsSuppressed().Subscribe(_ => { }, _ => suppressedCompleted = true);
            using var s5 = service.Bindings.ObserveIsRebinding().Subscribe(_ => { }, _ => rebindingCompleted = true);

            Assert.That(buttonCompleted, Is.True);
            Assert.That(mapsCompleted, Is.True);
            Assert.That(bindingsCompleted, Is.True);
            Assert.That(suppressedCompleted, Is.True);
            Assert.That(rebindingCompleted, Is.True);
        }

        [Test]
        public void Observables_InvalidHandlesOrNullArguments_Throw()
        {
            InputButton defaultButton = default;
            InputValue<Vector2> defaultValue = default;

            Assert.Throws<InvalidOperationException>(() => defaultButton.ObserveStarted());
            Assert.Throws<InvalidOperationException>(() => defaultButton.ObservePerformed());
            Assert.Throws<InvalidOperationException>(() => defaultButton.ObserveCanceled());
            Assert.Throws<InvalidOperationException>(() => defaultValue.ObserveStarted());
            Assert.Throws<InvalidOperationException>(() => defaultValue.ObservePerformed());
            Assert.Throws<InvalidOperationException>(() => defaultValue.ObserveCanceled());
            Assert.Throws<ArgumentNullException>(() => InputR3Extensions.ObserveActiveMapsChanged(null!));
            Assert.Throws<ArgumentNullException>(() => InputR3Extensions.ObserveIsSuppressed(null!));
            Assert.Throws<ArgumentNullException>(() => InputR3Extensions.ObserveBindingsChanged(null!));
            Assert.Throws<ArgumentNullException>(() => InputR3Extensions.ObserveIsRebinding(null!));
        }

        [Test]
        public void ReplayCurrent_WhenInitialOnNextThrows_DoesNotLeakSubscription()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);

            var previousHandler = ObservableSystem.GetUnhandledExceptionHandler();
            ObservableSystem.RegisterUnhandledExceptionHandler(static ex => throw ex);

            try
            {
                var suppressedCalls = 0;
                Assert.Throws<InvalidOperationException>(() =>
                    service
                        .ObserveIsSuppressed(replayCurrent: true)
                        .Subscribe(
                            new ThrowingObserver<bool>(_ =>
                            {
                                suppressedCalls++;
                                throw new InvalidOperationException("boom");
                            })
                        )
                );

                var rebindingCalls = 0;
                Assert.Throws<InvalidOperationException>(() =>
                    service
                        .Bindings.ObserveIsRebinding(replayCurrent: true)
                        .Subscribe(
                            new ThrowingObserver<bool>(_ =>
                            {
                                rebindingCalls++;
                                throw new InvalidOperationException("boom");
                            })
                        )
                );

                using (service.Suppress()) { }
                using (var cts = new CancellationTokenSource())
                {
                    var rebindTask = service.Bindings.RebindAsync(master.Player.Jump, 0, cts.Token);
                    cts.Cancel();
                    _ = rebindTask;
                }

                Assert.That(suppressedCalls, Is.EqualTo(1));
                Assert.That(rebindingCalls, Is.EqualTo(1));
            }
            finally
            {
                ObservableSystem.RegisterUnhandledExceptionHandler(previousHandler);
            }
        }

        [Test]
        public void ReplayCurrentFalse_AndValueAfterDispose_BehaveAsExpected()
        {
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var move = service.GetValue<Vector2>(master.Player.Move);

            var suppressed = new List<bool>();
            var rebinding = new List<bool>();
            using var s1 = service.ObserveIsSuppressed(replayCurrent: false).Subscribe(suppressed.Add);
            using var s2 = service.Bindings.ObserveIsRebinding(replayCurrent: false).Subscribe(rebinding.Add);

            Assert.That(suppressed, Is.Empty);
            Assert.That(rebinding, Is.Empty);

            s1.Dispose();
            using (service.Suppress()) { }
            Assert.That(suppressed, Is.Empty);

            service.Dispose();
            var valueCompleted = false;
            using var s3 = move.ObservePerformed().Subscribe(_ => { }, _ => valueCompleted = true);
            Assert.That(valueCompleted, Is.True);
        }

        [Test]
        public void ObserveDevicesHintsAdjustmentsAndToggleIsActive_EmitAndDeduplicate()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var gamepad = InputSystem.AddDevice<Gamepad>();
            using var master = new TestInputMaster();
            using var service = InputService
                .FromAsset(master.Asset)
                .WithInitialMap(master.Player)
                .WithDeviceSwitchThresholds(0.25f, 12f, 0f)
                .Build();

            var families = new List<InputDeviceFamily>();
            var activeDevices = new List<InputDevice?>();
            var adjustmentChanges = 0;
            var hintChanges = 0;
            var jumpHints = new List<InputHint>();
            var crouchStates = new List<bool>();

            var interact = service.GetButton(master.Player.Interact);
            service.Adjustments.SetButtonMode(master.Player.Interact, ButtonActivationMode.Toggle);

            using var s1 = service.Devices.ObserveActiveDeviceFamily().Subscribe(families.Add);
            using var s2 = service.Devices.ObserveActiveDevice().Subscribe(activeDevices.Add);
            using var s3 = service.Adjustments.ObserveAdjustmentsChanged().Subscribe(_ => adjustmentChanges++);
            using var s4 = service.Hints.ObserveHintsChanged().Subscribe(_ => hintChanges++);
            using var s5 = service.Hints.ObserveHint(master.Player.Jump).Subscribe(jumpHints.Add);
            using var s6 = interact.ObserveIsActive().Subscribe(crouchStates.Add);

            Assert.That(families, Has.Count.EqualTo(1));
            Assert.That(activeDevices, Has.Count.EqualTo(1));
            Assert.That(jumpHints, Has.Count.EqualTo(1));
            Assert.That(crouchStates, Is.EqualTo(new[] { false }));

            Press(keyboard.spaceKey);
            Release(keyboard.spaceKey);
            Assert.That(families[families.Count - 1], Is.EqualTo(InputDeviceFamily.KeyboardMouse));
            Assert.That(activeDevices[activeDevices.Count - 1], Is.SameAs(keyboard));

            // 関係ないアクションのバインド変更では Jump の ObserveHint は重複抑止される
            var jumpHintsBefore = jumpHints.Count;
            var interactIndex = 0;
            service.Bindings.SetBinding(master.Player.Interact, interactIndex, "<Keyboard>/q");
            Assert.That(hintChanges, Is.GreaterThanOrEqualTo(1));
            Assert.That(jumpHints.Count, Is.EqualTo(jumpHintsBefore));

            Press(gamepad.buttonSouth);
            Release(gamepad.buttonSouth);
            Assert.That(families[families.Count - 1], Is.EqualTo(InputDeviceFamily.GenericGamepad));
            Assert.That(jumpHints.Count, Is.GreaterThan(jumpHintsBefore));

            service.Adjustments.VibrationScale = 0.5f;
            Assert.That(adjustmentChanges, Is.GreaterThanOrEqualTo(1));

            Press(keyboard.qKey);
            Release(keyboard.qKey);
            Assert.That(crouchStates[crouchStates.Count - 1], Is.True);
        }

        [Test]
        public void ObserveSessionAndDeviceLossEvents_EmitAndCompleteOnDispose()
        {
            var pad = InputSystem.AddDevice<Gamepad>();
            using var template = new TestInputMaster();
            using var session = InputSession.FromTemplate(template.Asset).Build();

            var joined = new List<InputPlayer>();
            var left = new List<InputPlayer>();
            var lost = new List<(InputPlayer Player, InputDevice Device)>();
            var regained = new List<(InputPlayer Player, InputDevice Device)>();
            var completedCount = 0;

            using var s1 = session.ObservePlayerJoined().Subscribe(joined.Add, _ => completedCount++);
            using var s2 = session.ObservePlayerLeft().Subscribe(left.Add, _ => completedCount++);
            using var s3 = session.ObservePlayerDeviceLost().Subscribe(lost.Add, _ => completedCount++);
            using var s4 = session.ObservePlayerDeviceRegained().Subscribe(regained.Add, _ => completedCount++);

            var player = session.Join(pad);
            Assert.That(joined, Has.Count.EqualTo(1));
            Assert.That(joined[0], Is.SameAs(player));

            var isLostStates = new List<bool>();
            var deviceLostEvents = new List<InputDevice>();
            var deviceRegainedEvents = new List<InputDevice>();
            var assignedChanges = 0;

            using var d1 = player.Input.Devices.ObserveIsDeviceLost().Subscribe(isLostStates.Add);
            using var d2 = player.Input.Devices.ObserveDeviceLost().Subscribe(deviceLostEvents.Add);
            using var d3 = player.Input.Devices.ObserveDeviceRegained().Subscribe(deviceRegainedEvents.Add);
            using var d4 = player.Input.Devices.ObserveAssignedDevicesChanged().Subscribe(_ => assignedChanges++);

            Assert.That(isLostStates, Is.EqualTo(new[] { false }));

            InputSystem.RemoveDevice(pad);
            Assert.That(isLostStates, Is.EqualTo(new[] { false, true }));
            Assert.That(deviceLostEvents, Has.Count.EqualTo(1));
            Assert.That(lost, Has.Count.EqualTo(1));
            Assert.That(lost[0].Player, Is.SameAs(player));

            var replacement = InputSystem.AddDevice<Gamepad>();
            Press(replacement.buttonSouth);
            Release(replacement.buttonSouth);
            Assert.That(isLostStates[isLostStates.Count - 1], Is.False);
            Assert.That(deviceRegainedEvents, Has.Count.EqualTo(1));
            Assert.That(regained, Has.Count.EqualTo(1));
            Assert.That(assignedChanges, Is.GreaterThanOrEqualTo(1));

            session.Leave(player);
            Assert.That(left, Has.Count.EqualTo(1));

            session.Dispose();
            Assert.That(completedCount, Is.EqualTo(4));

            var postDisposeCompleted = false;
            using var s5 = session.ObservePlayerJoined().Subscribe(_ => { }, _ => postDisposeCompleted = true);
            Assert.That(postDisposeCompleted, Is.True);
        }

        private sealed class ThrowingObserver<T> : Observer<T>
        {
            private readonly Action<T> _onNext;

            public ThrowingObserver(Action<T> onNext) => _onNext = onNext;

            protected override void OnNextCore(T value) => _onNext(value);

            protected override void OnErrorResumeCore(Exception error) => throw error;

            protected override void OnCompletedCore(Result result) { }
        }
    }
}
