using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input.Tests
{
    public sealed class InputAdjustmentsPlayModeTests : InputTestFixture
    {
        private const float Tolerance = 1e-3f;
        private float _originalDeadzoneMin;
        private float _originalDeadzoneMax;

        public override void Setup()
        {
            base.Setup();
            _originalDeadzoneMin = InputSystem.settings.defaultDeadzoneMin;
            _originalDeadzoneMax = InputSystem.settings.defaultDeadzoneMax;
            InputSystem.settings.defaultDeadzoneMin = 0f;
            InputSystem.settings.defaultDeadzoneMax = 1f;
        }

        public override void TearDown()
        {
            InputSystem.settings.defaultDeadzoneMin = _originalDeadzoneMin;
            InputSystem.settings.defaultDeadzoneMax = _originalDeadzoneMax;
            base.TearDown();
        }

        [Test]
        public void LookAndMoveStick_AppliesAdjustmentsWhileReadRawReturnsUnmodifiedValue()
        {
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = new InputService(asset);
                var look = service.GetValue<Vector2>("Player", "Look", InputAdjustmentRole.Look);
                service.SwitchMap("Player");

                service.Adjustments.LookStick = new StickSettings(
                    innerDeadzone: 0.1f,
                    outerDeadzone: 0.9f,
                    deadzoneShape: DeadzoneShape.Radial,
                    responseCurve: 1.0f,
                    sensitivityX: 2.0f,
                    sensitivityY: 1.5f,
                    invertX: false,
                    invertY: true
                );

                var performedValues = new List<Vector2>();
                using var sub = look.OnPerformed(v => performedValues.Add(v));

                Set(gamepad.rightStick, new Vector2(0.5f, 0.0f));
                Assert.That(look.ReadRaw().x, Is.EqualTo(0.5f).Within(Tolerance));
                Assert.That(look.Read().x, Is.EqualTo(1.0f).Within(Tolerance));
                Assert.That(performedValues, Has.Count.GreaterThanOrEqualTo(1));
                Assert.That(performedValues[performedValues.Count - 1].x, Is.EqualTo(1.0f).Within(Tolerance));

                service.Adjustments.GlobalAdsMultiplier = 0.5f;
                using (service.Adjustments.PushAimContext("ADS"))
                {
                    Assert.That(look.Read().x, Is.EqualTo(0.5f).Within(Tolerance));
                }

                service.Adjustments.UsePerContextAimMultipliers = true;
                service.Adjustments.SetAimContext("Scope", new AimContextSettings(0.25f, 2.0f));
                using (service.Adjustments.PushAimContext("Scope"))
                {
                    // normalized = 0.5, curve = 2.0 -> 0.25, sens = 2.0, aim = 0.25 -> 0.125
                    Assert.That(look.Read().x, Is.EqualTo(0.125f).Within(Tolerance));
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [Test]
        public void MouseLook_AppliesPointerSettingsAndAimMultiplier()
        {
            var mouse = InputSystem.AddDevice<Mouse>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = new InputService(asset);
                var look = service.GetValue<Vector2>("Player", "Look", InputAdjustmentRole.Look);
                service.SwitchMap("Player");

                service.Adjustments.MouseLook = new PointerSettings(
                    sensitivityX: 2.0f,
                    sensitivityY: 0.5f,
                    invertX: true,
                    invertY: false
                );
                service.Adjustments.GlobalAdsMultiplier = 0.5f;

                Set(mouse.delta, new Vector2(10f, 4f));
                Assert.That(look.ReadRaw(), Is.EqualTo(new Vector2(10f, 4f)));
                Assert.That(look.Read().x, Is.EqualTo(-20f).Within(Tolerance));
                Assert.That(look.Read().y, Is.EqualTo(2f).Within(Tolerance));

                using (service.Adjustments.PushAimContext("ADS"))
                {
                    Assert.That(look.Read().x, Is.EqualTo(-10f).Within(Tolerance));
                    Assert.That(look.Read().y, Is.EqualTo(1f).Within(Tolerance));
                }
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [Test]
        public void OuterBoost_RampsOverTimeAtOuterEdgeAndResetsWhenReleased()
        {
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = new InputService(asset);
                var look = service.GetValue<Vector2>("Player", "Look", InputAdjustmentRole.Look);
                service.SwitchMap("Player");

                service.Adjustments.LookStick = new StickSettings(
                    innerDeadzone: 0.1f,
                    outerDeadzone: 0.9f,
                    deadzoneShape: DeadzoneShape.Radial,
                    responseCurve: 1.0f,
                    sensitivityX: 1.0f,
                    sensitivityY: 1.0f,
                    outerBoost: new OuterBoostSettings(
                        extraSensitivityX: 2.0f,
                        extraSensitivityY: 0.0f,
                        rampUpDelaySeconds: 0.1f,
                        rampUpDurationSeconds: 0.2f
                    )
                );

                var now = 10.0;
                service.Adjustments.TimeProvider = () => now;
                InputSystem.Update();

                Set(gamepad.rightStick, new Vector2(1.0f, 0.0f));
                Assert.That(look.Read().x, Is.EqualTo(1.0f).Within(Tolerance));

                now += 0.2;
                InputSystem.Update();
                Assert.That(look.Read().x, Is.EqualTo(2.0f).Within(Tolerance));

                now += 0.2;
                InputSystem.Update();
                Assert.That(look.Read().x, Is.EqualTo(3.0f).Within(Tolerance));

                now += 0.1;
                Set(gamepad.rightStick, new Vector2(0.5f, 0.0f));
                Assert.That(look.Read().x, Is.EqualTo(0.5f).Within(Tolerance));
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [Test]
        public void ButtonMode_HoldAndToggleWithResetToggle()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);
            var jump = service.GetButton(master.Player.Jump);
            service.SwitchMap(master.Player);

            Assert.That(jump.IsActive, Is.False);
            Press(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.True);
            Release(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.False);

            service.Adjustments.SetButtonMode(master.Player.Jump, ButtonActivationMode.Toggle);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.True);
            Release(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.True);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.False);
            Release(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.False);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.True);
            Release(keyboard.spaceKey);

            jump.ResetToggle();
            Assert.That(jump.IsActive, Is.False);

            Press(keyboard.spaceKey);
            Assert.That(jump.IsActive, Is.True);
            Release(keyboard.spaceKey);

            service.Adjustments.SetButtonMode(master.Player.Jump, ButtonActivationMode.Hold);
            Assert.That(jump.IsActive, Is.False);
        }

        [Test]
        public void TriggerRole_AppliesPressThresholdAndTriggerCurve()
        {
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = new InputService(asset);
                var leftTriggerButton = service.GetButton("Player", "LeftTrigger", InputAdjustmentRole.LeftTrigger);
                var leftTriggerValue = service.GetValue<float>(
                    "Player",
                    "LeftTrigger",
                    InputAdjustmentRole.LeftTrigger
                );
                service.SwitchMap("Player");

                service.Adjustments.LeftTrigger = new TriggerSettings(
                    innerDeadzone: 0.1f,
                    outerDeadzone: 0.9f,
                    responseCurve: 1.0f,
                    sensitivity: 1.0f,
                    invert: false,
                    pressThreshold: 0.5f
                );

                Set(gamepad.leftTrigger, 0.3f);
                Assert.That(leftTriggerValue.Read(), Is.EqualTo(0.25f).Within(Tolerance));
                Assert.That(leftTriggerButton.IsPressed, Is.False);
                Assert.That(leftTriggerButton.WasPressedThisFrame, Is.False);

                Set(gamepad.leftTrigger, 0.6f);
                Assert.That(leftTriggerValue.Read(), Is.EqualTo(0.625f).Within(Tolerance));
                Assert.That(leftTriggerButton.IsPressed, Is.True);
                Assert.That(leftTriggerButton.WasPressedThisFrame, Is.True);
                Assert.That(leftTriggerButton.WasPerformedThisFrame, Is.True);

                InputSystem.Update();
                Assert.That(leftTriggerButton.IsPressed, Is.True);
                Assert.That(leftTriggerButton.WasPressedThisFrame, Is.False);

                Set(gamepad.leftTrigger, 0.2f);
                Assert.That(leftTriggerButton.IsPressed, Is.False);
                Assert.That(leftTriggerButton.WasReleasedThisFrame, Is.True);
            }
            finally
            {
                UnityEngine.Object.Destroy(asset);
            }
        }

        [Test]
        public void OnScreenVirtualDevice_BypassesAdjustmentsCompletely()
        {
            var asset = TestInputMaster.CreateExtendedAsset();
            var acquired = OnScreenDevicePool.AcquireVector2Control("<Gamepad>/leftStick");
            try
            {
                using var service = new InputService(asset);
                var move = service.GetValue<Vector2>("Player", "Move", InputAdjustmentRole.Move);
                service.SwitchMap("Player");

                service.Adjustments.MoveStick = new StickSettings(
                    innerDeadzone: 0.4f,
                    outerDeadzone: 0.8f,
                    deadzoneShape: DeadzoneShape.Radial,
                    responseCurve: 2.5f,
                    sensitivityX: 3.0f,
                    sensitivityY: 3.0f,
                    invertX: true,
                    invertY: true
                );

                var input = new Vector2(0.25f, 0.15f);
                InputSystem.QueueDeltaStateEvent(acquired.Control, input);
                InputSystem.Update();

                Assert.That(move.ReadRaw().x, Is.EqualTo(input.x).Within(Tolerance));
                Assert.That(move.ReadRaw().y, Is.EqualTo(input.y).Within(Tolerance));
                Assert.That(move.Read(), Is.EqualTo(move.ReadRaw()));
            }
            finally
            {
                OnScreenDevicePool.Release(acquired.LayoutName, acquired.Device);
                UnityEngine.Object.Destroy(asset);
            }
        }
    }
}
