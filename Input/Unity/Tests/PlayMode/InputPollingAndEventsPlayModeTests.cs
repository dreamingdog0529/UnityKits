using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputPollingAndEventsPlayModeTests : InputTestFixture
    {
        [Test]
        public void PollingButton_OnDisabledAndEnabledMaps_ReflectsInputState()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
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
            var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var move = service.GetValue<Vector2>(master.Player.Move);
            service.SwitchMap(master.Player);

            var contexts = new List<Vector2>();
            using var sub = move.OnStarted(ctx => contexts.Add(ctx.ReadValue<Vector2>()));

            Press(keyboard.wKey);
            Assert.That(contexts, Has.Count.GreaterThanOrEqualTo(1));
        }
    }
}
