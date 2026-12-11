using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;

namespace UnityKits.Input.Tests
{
    public sealed class InputHintsPlayModeTests : InputTestFixture
    {
        private const float ZeroCooldownSeconds = 0f;
        private const float DefaultStickThreshold = 0.25f;
        private const float DefaultPointerPixels = 12f;

        [Test]
        public void ActiveDeviceSwitch_BetweenKeyboardAndGamepad_UpdatesHintsAndFiresChanged()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = InputService
                    .FromAsset(asset)
                    .WithDeviceSwitchThresholds(DefaultStickThreshold, DefaultPointerPixels, ZeroCooldownSeconds)
                    .Build();

                var hintsChangedCount = 0;
                service.Hints.Changed += () => hintsChangedCount++;

                Press(keyboard.spaceKey);
                Release(keyboard.spaceKey);

                Assert.That(hintsChangedCount, Is.EqualTo(1));
                Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));

                var kbJump = service.Hints.GetHint("Player", "Jump");
                var kbMove = service.Hints.GetHint("Player", "Move");
                Assert.That(kbJump.IsBound, Is.True);
                Assert.That(kbJump.Parts[0].GlyphKey, Is.EqualTo("keyboard/space"));
                Assert.That(kbMove.Kind, Is.EqualTo(InputHintKind.CompositeVector2));

                Press(gamepad.buttonSouth);
                Release(gamepad.buttonSouth);

                Assert.That(hintsChangedCount, Is.EqualTo(2));
                Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.GenericGamepad));

                var padJump = service.Hints.GetHint("Player", "Jump");
                var padMove = service.Hints.GetHint("Player", "Move");
                Assert.That(padJump.IsBound, Is.True);
                Assert.That(padJump.Parts[0].GlyphKey, Is.EqualTo("gamepad/buttonSouth"));
                Assert.That(padMove.Kind, Is.EqualTo(InputHintKind.Single));
                Assert.That(padMove.Parts[0].GlyphKey, Is.EqualTo("gamepad/leftStick"));

                Press(keyboard.eKey);
                Release(keyboard.eKey);

                Assert.That(hintsChangedCount, Is.EqualTo(3));
                Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));
                Assert.That(service.Hints.GetHint("Player", "Jump").Parts[0].GlyphKey, Is.EqualTo("keyboard/space"));
            }
            finally
            {
                Object.Destroy(asset);
            }
        }

        [Test]
        public void ActiveDeviceSwitch_BetweenKeyboardAndMouse_DoesNotFireHintsChangedWhenFamilyAndSchemeUnchanged()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = InputService
                    .FromAsset(asset)
                    .WithDeviceSwitchThresholds(DefaultStickThreshold, DefaultPointerPixels, ZeroCooldownSeconds)
                    .Build();

                var deviceChangedCount = 0;
                var hintsChangedCount = 0;
                service.Devices.ActiveDeviceChanged += () => deviceChangedCount++;
                service.Hints.Changed += () => hintsChangedCount++;

                Press(keyboard.eKey);
                Release(keyboard.eKey);

                Assert.That(deviceChangedCount, Is.EqualTo(1));
                Assert.That(hintsChangedCount, Is.EqualTo(1));
                Assert.That(service.Devices.ActiveDevice, Is.EqualTo(keyboard));
                Assert.That(service.Devices.ActiveControlScheme, Is.EqualTo("Keyboard&Mouse"));

                var cachedHint = service.Hints.GetHint("Player", "Interact");

                // Keyboard -> Mouse では ActiveDevice は切り替わるが、Family と ControlScheme は不変のため Hints.Changed は発火しない
                Press(mouse.leftButton);
                Release(mouse.leftButton);

                Assert.That(deviceChangedCount, Is.EqualTo(2));
                Assert.That(service.Devices.ActiveDevice, Is.EqualTo(mouse));
                Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.KeyboardMouse));
                Assert.That(service.Devices.ActiveControlScheme, Is.EqualTo("Keyboard&Mouse"));
                Assert.That(hintsChangedCount, Is.EqualTo(1));
                Assert.That(ReferenceEquals(cachedHint, service.Hints.GetHint("Player", "Interact")), Is.True);

                Press(keyboard.spaceKey);
                Release(keyboard.spaceKey);

                Assert.That(deviceChangedCount, Is.EqualTo(3));
                Assert.That(service.Devices.ActiveDevice, Is.EqualTo(keyboard));
                Assert.That(hintsChangedCount, Is.EqualTo(1));
            }
            finally
            {
                Object.Destroy(asset);
            }
        }

        [Test]
        public void ForcedDeviceFamily_SuppressesHintsChangedOnPhysicalDeviceSwitch()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                using var service = InputService
                    .FromAsset(asset)
                    .WithDeviceSwitchThresholds(DefaultStickThreshold, DefaultPointerPixels, ZeroCooldownSeconds)
                    .Build();

                service.Hints.ForcedDeviceFamily = InputDeviceFamily.PlayStation;

                var hintsChangedCount = 0;
                service.Hints.Changed += () => hintsChangedCount++;

                Press(keyboard.spaceKey);
                Release(keyboard.spaceKey);
                Press(gamepad.buttonSouth);
                Release(gamepad.buttonSouth);

                Assert.That(hintsChangedCount, Is.EqualTo(0));
                Assert.That(service.Hints.EffectiveDeviceFamily, Is.EqualTo(InputDeviceFamily.PlayStation));
                Assert.That(
                    service.Hints.GetHint("Player", "Jump").Parts[0].GlyphKey,
                    Is.EqualTo("playstation/buttonSouth")
                );
            }
            finally
            {
                Object.Destroy(asset);
            }
        }

        [Test]
        public void DisposedService_DoesNotFireHintsChangedOnSubsequentDeviceInput()
        {
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var gamepad = InputSystem.AddDevice<Gamepad>();
            var asset = TestInputMaster.CreateExtendedAsset();
            try
            {
                var service = InputService
                    .FromAsset(asset)
                    .WithDeviceSwitchThresholds(DefaultStickThreshold, DefaultPointerPixels, ZeroCooldownSeconds)
                    .Build();

                var hintsChangedCount = 0;
                service.Hints.Changed += () => hintsChangedCount++;

                Press(keyboard.spaceKey);
                Release(keyboard.spaceKey);
                Assert.That(hintsChangedCount, Is.EqualTo(1));

                service.Dispose();

                Press(gamepad.buttonSouth);
                Release(gamepad.buttonSouth);
                Press(keyboard.eKey);
                Release(keyboard.eKey);

                Assert.That(hintsChangedCount, Is.EqualTo(1));
            }
            finally
            {
                Object.Destroy(asset);
            }
        }
    }
}
