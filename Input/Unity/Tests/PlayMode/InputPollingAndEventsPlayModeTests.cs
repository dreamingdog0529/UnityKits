using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace UnityKits.Input.Tests
{
    public sealed class InputPollingAndEventsPlayModeTests : InputTestFixture
    {
        [Test]
        public void PollingButton_OnDisabledAndEnabledMaps_ReflectsInputState()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsEnabled, Is.False);
            Assert.That(jump.IsPressed, Is.False);
            Assert.That(jump.WasPressedThisFrame, Is.False);
            Assert.That(jump.WasPerformedThisFrame, Is.False);
            Assert.That(jump.WasReleasedThisFrame, Is.False);
            Release(keyboard.spaceKey);

            service.SwitchMap(master.Player);
            Assert.That(jump.IsEnabled, Is.True);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsPressed, Is.True);
            Assert.That(jump.WasPressedThisFrame, Is.True);
            Assert.That(jump.WasPerformedThisFrame, Is.True);
            Assert.That(jump.WasReleasedThisFrame, Is.False);

            InputSystem.Update();
            Assert.That(jump.IsPressed, Is.True);
            Assert.That(jump.WasPressedThisFrame, Is.False);
            Assert.That(jump.WasPerformedThisFrame, Is.False);
            Assert.That(jump.WasReleasedThisFrame, Is.False);

            Release(keyboard.spaceKey);
            Assert.That(jump.IsPressed, Is.False);
            Assert.That(jump.WasPressedThisFrame, Is.False);
            Assert.That(jump.WasReleasedThisFrame, Is.True);
        }

        [Test]
        public void PollingButton_WhenMapDisabledOnSameFrameAfterPress_ReturnsFalse()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.SwitchMap(master.Player);

            Press(keyboard.spaceKey);
            Assert.That(jump.WasPressedThisFrame, Is.True);

            service.SwitchMap(master.UI);
            Assert.That(jump.IsEnabled, Is.False);
            Assert.That(jump.IsPressed, Is.False);
            Assert.That(jump.WasPressedThisFrame, Is.False);
            Assert.That(jump.WasPerformedThisFrame, Is.False);
            Assert.That(jump.WasReleasedThisFrame, Is.False);
        }

        [Test]
        public void PollingValue_OnDisabledAndEnabledMaps_ReadsVector2AndResumesWhileHeld()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var move = service.GetValue<Vector2>(master.Player.Move);

            Press(keyboard.wKey);
            Assert.That(move.IsEnabled, Is.False);
            Assert.That(move.Read(), Is.EqualTo(Vector2.zero));
            Release(keyboard.wKey);

            service.SwitchMap(master.Player);
            Press(keyboard.wKey);
            Assert.That(move.IsEnabled, Is.True);
            Assert.That(move.Read(), Is.EqualTo(Vector2.up));

            var uiScope = service.PushMap(master.UI);
            Assert.That(move.IsEnabled, Is.False);
            Assert.That(move.Read(), Is.EqualTo(Vector2.zero));

            uiScope.Dispose();
            InputSystem.Update();
            Assert.That(move.IsEnabled, Is.True);
            Assert.That(move.Read(), Is.EqualTo(Vector2.up));
        }

        [Test]
        public void SwitchFrameGuard_SuppressesEdgeReadsOnActivationStepAndAllowsNextStep()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var asset = TestInputMaster.CreateSharedEscapeAsset();
            using var service = new InputService(asset);

            var playerPause = service.GetButton("Player", "Pause");
            var uiCancel = service.GetButton("UI", "Cancel");

            service.SwitchMap("Player");
            var uiScope = service.PushMap("UI");
            InputSystem.Update();

            var cancelCount = 0;
            uiCancel.OnPerformed(() =>
            {
                cancelCount++;
                uiScope.Dispose();
            });

            Press(keyboard.escapeKey);

            Assert.That(cancelCount, Is.EqualTo(1));
            Assert.That(playerPause.IsEnabled, Is.True);
            Assert.That(playerPause.WasPressedThisFrame, Is.False);
            Assert.That(playerPause.WasPerformedThisFrame, Is.False);
            Assert.That(playerPause.WasReleasedThisFrame, Is.False);

            Release(keyboard.escapeKey);
            Press(keyboard.escapeKey);

            Assert.That(playerPause.WasPressedThisFrame, Is.True);
            Assert.That(playerPause.WasPerformedThisFrame, Is.True);
        }

        [Test]
        public void DifferentialSwitch_KeepsUnchangedMapUnguarded()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);

            service.SwitchMaps(new InputActionMap[] { master.Player, master.Camera });
            Press(keyboard.spaceKey);
            Assert.That(jump.WasPressedThisFrame, Is.True);

            service.SwitchMaps(new InputActionMap[] { master.Player, master.Overlay });
            Assert.That(jump.IsPressed, Is.True);
            Assert.That(jump.WasPressedThisFrame, Is.True);
        }

        [Test]
        public void ButtonSubscriptions_DisposeByReturnedDisposableByTokenAndByServiceDispose()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.SwitchMap(master.Player);

            var started = 0;
            var performed = 0;
            var canceled = 0;
            var contextPerformed = 0;

            var disposableSub = jump.OnStarted(() => started++);
            using var cts = new CancellationTokenSource();
            jump.OnPerformed(() => performed++, cts.Token);
            jump.OnCanceled(() => canceled++);
            jump.OnPerformed(_ => contextPerformed++);

            Press(keyboard.spaceKey);
            Release(keyboard.spaceKey);
            Assert.That(started, Is.EqualTo(1));
            Assert.That(performed, Is.EqualTo(1));
            Assert.That(canceled, Is.EqualTo(1));
            Assert.That(contextPerformed, Is.EqualTo(1));

            disposableSub.Dispose();
            disposableSub.Dispose();
            cts.Cancel();

            Press(keyboard.spaceKey);
            Release(keyboard.spaceKey);
            Assert.That(started, Is.EqualTo(1));
            Assert.That(performed, Is.EqualTo(1));
            Assert.That(canceled, Is.EqualTo(2));
            Assert.That(contextPerformed, Is.EqualTo(2));

            service.Dispose();
            master.Asset.Enable();
            Press(keyboard.spaceKey);
            Release(keyboard.spaceKey);
            Assert.That(canceled, Is.EqualTo(2));
            Assert.That(contextPerformed, Is.EqualTo(2));
            master.Asset.Disable();
        }

        [Test]
        public void ValueSubscriptions_ReceiveValuesSurviveMapSwitchesAndFireCanceledOnDisable()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var move = service.GetValue<Vector2>(master.Player.Move);
            service.SwitchMap(master.Player);

            var startedValues = new List<Vector2>();
            var performedValues = new List<Vector2>();
            var canceledCount = 0;

            using var s1 = move.OnStarted(v => startedValues.Add(v));
            using var s2 = move.OnPerformed(v => performedValues.Add(v));
            using var s3 = move.OnCanceled(() => canceledCount++);

            Press(keyboard.wKey);
            Assert.That(startedValues, Has.Count.GreaterThanOrEqualTo(1));
            Assert.That(performedValues[performedValues.Count - 1], Is.EqualTo(Vector2.up));

            var uiScope = service.PushMap(master.UI);
            Assert.That(canceledCount, Is.EqualTo(1));

            Release(keyboard.wKey);
            uiScope.Dispose();

            Press(keyboard.dKey);
            Assert.That(performedValues[performedValues.Count - 1], Is.EqualTo(Vector2.right));
        }

        [Test]
        public void SwitchFrameGuard_SuppressesWasReleasedThisFrameOnSameStepAfterActivation()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var asset = TestInputMaster.CreateSharedEscapeAsset();
            using var service = new InputService(asset);
            var playerPause = service.GetButton("Player", "Pause");

            service.SwitchMap("UI");
            Press(keyboard.escapeKey);

            // 押下中のまま Player へ切替し、同一ステップで離しても WasReleasedThisFrame は抑制される
            service.SwitchMap("Player");
            Release(keyboard.escapeKey);
            Assert.That(playerPause.WasReleasedThisFrame, Is.False);

            // 次ステップ以降は正常にエッジを読み取れる
            InputSystem.Update();
            Press(keyboard.escapeKey);
            Assert.That(playerPause.WasPressedThisFrame, Is.True);
        }

        [Test]
        public void ValueOnStarted_WithCallbackContext_ReceivesContext()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var move = service.GetValue<Vector2>(master.Player.Move);
            service.SwitchMap(master.Player);

            var contexts = new List<Vector2>();
            using var sub = move.OnStarted(ctx => contexts.Add(ctx.ReadValue<Vector2>()));

            Press(keyboard.wKey);
            Assert.That(contexts, Has.Count.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Suppress_BlocksPollingAndEventsWhileActiveAndResumesAfterDispose()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.SwitchMap(master.Player);

            var performedCount = 0;
            using var sub = jump.OnPerformed(() => performedCount++);

            using (service.Suppress())
            {
                Press(keyboard.spaceKey);
                Assert.That(jump.IsEnabled, Is.False);
                Assert.That(jump.IsPressed, Is.False);
                Assert.That(jump.WasPressedThisFrame, Is.False);
                Assert.That(jump.WasPerformedThisFrame, Is.False);
                Assert.That(performedCount, Is.EqualTo(0));
                Release(keyboard.spaceKey);
            }

            InputSystem.Update();
            Press(keyboard.spaceKey);
            Assert.That(jump.IsEnabled, Is.True);
            Assert.That(jump.IsPressed, Is.True);
            Assert.That(jump.WasPressedThisFrame, Is.True);
            Assert.That(performedCount, Is.EqualTo(1));
            Release(keyboard.spaceKey);
        }

        [Test]
        public void BindBackRouter_ExternalTokenCancel_UnsubscribesAndCancelsInFlightHandler()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var cancel = service.GetButton(master.UI.Cancel);
            service.SwitchMap(master.UI);

            var router = new BackInputRouter();
            var invocationCount = 0;
            CancellationToken capturedToken = default;
            var tcs = new TaskCompletionSource<bool>();
            using var reg = router.RegisterScreen(async ct =>
            {
                invocationCount++;
                capturedToken = ct;
                await tcs.Task;
                return true;
            });

            using var externalCts = new CancellationTokenSource();
            using var binding = cancel.BindBackRouter(router, cancellationToken: externalCts.Token);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(invocationCount, Is.EqualTo(1));
            Assert.That(capturedToken.CanBeCanceled, Is.True);
            Assert.That(capturedToken.IsCancellationRequested, Is.False);

            externalCts.Cancel();
            Assert.That(capturedToken.IsCancellationRequested, Is.True);
            tcs.TrySetCanceled(capturedToken);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(invocationCount, Is.EqualTo(1));
        }

        [Test]
        public void BindBackRouter_ServiceDispose_CancelsInFlightHandlerAndAllowsDoubleDispose()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var cancel = service.GetButton(master.UI.Cancel);
            service.SwitchMap(master.UI);

            var router = new BackInputRouter();
            var invocationCount = 0;
            CancellationToken capturedToken = default;
            var tcs = new TaskCompletionSource<bool>();
            using var reg = router.RegisterScreen(async ct =>
            {
                invocationCount++;
                capturedToken = ct;
                await tcs.Task;
                return true;
            });

            var binding = cancel.BindBackRouter(router);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(invocationCount, Is.EqualTo(1));
            Assert.That(capturedToken.IsCancellationRequested, Is.False);

            service.Dispose();
            Assert.That(capturedToken.IsCancellationRequested, Is.True);
            tcs.TrySetCanceled(capturedToken);

            Assert.DoesNotThrow(() => binding.Dispose());
            Assert.DoesNotThrow(() => binding.Dispose());
        }

        [Test]
        public void BindBackRouter_DoubleDispose_IsIdempotentAndCancelsInFlightHandler()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var cancel = service.GetButton(master.UI.Cancel);
            service.SwitchMap(master.UI);

            var router = new BackInputRouter();
            var invocationCount = 0;
            CancellationToken capturedToken = default;
            var tcs = new TaskCompletionSource<bool>();
            using var reg = router.RegisterScreen(async ct =>
            {
                invocationCount++;
                capturedToken = ct;
                await tcs.Task;
                return true;
            });

            var binding = cancel.BindBackRouter(router);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);

            Assert.That(invocationCount, Is.EqualTo(1));
            Assert.That(capturedToken.IsCancellationRequested, Is.False);

            binding.Dispose();
            Assert.That(capturedToken.IsCancellationRequested, Is.True);
            Assert.DoesNotThrow(() => binding.Dispose());
            tcs.TrySetCanceled(capturedToken);

            Press(keyboard.escapeKey);
            Release(keyboard.escapeKey);
            Assert.That(invocationCount, Is.EqualTo(1));
        }

        [Test]
        public void BindBackRouter_WhenHandlerThrows_InvokesOnErrorOrLogsException()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var cancel = service.GetButton(master.UI.Cancel);
            service.SwitchMap(master.UI);

            var router = new BackInputRouter();
            using var reg = router.RegisterScreen(() => throw new InvalidOperationException("router boom"));

            Exception? caught = null;
            using (cancel.BindBackRouter(router, onError: ex => caught = ex))
            {
                Press(keyboard.escapeKey);
                Release(keyboard.escapeKey);
            }

            Assert.That(caught, Is.TypeOf<InvalidOperationException>());
            Assert.That(caught!.Message, Is.EqualTo("router boom"));

            LogAssert.Expect(LogType.Exception, new Regex("router boom"));
            using (cancel.BindBackRouter(router, onError: null))
            {
                Press(keyboard.escapeKey);
                Release(keyboard.escapeKey);
            }
        }

        [Test]
        public void BindBackRouter_InvalidArgumentsDefaultButtonAndDisposedService_ThrowsExpectedExceptions()
        {
            using var master = new TestInputMaster();
            var service = new InputService(master.Asset);
            var cancel = service.GetButton(master.UI.Cancel);
            var router = new BackInputRouter();

            Assert.Throws<ArgumentNullException>(() => cancel.BindBackRouter(null!));
            Assert.Throws<InvalidOperationException>(() => default(InputButton).BindBackRouter(router));

            using var preCanceled = new CancellationTokenSource();
            preCanceled.Cancel();
            var noop = cancel.BindBackRouter(router, cancellationToken: preCanceled.Token);
            Assert.DoesNotThrow(() => noop.Dispose());

            service.Dispose();
            Assert.Throws<ObjectDisposedException>(() => cancel.BindBackRouter(router));
        }
    }
}
