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
