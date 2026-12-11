using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Haptics;
using UnityKits.Input.OnScreenControls;

namespace UnityKits.Input.Tests
{
    public sealed class InputDevicesTests
    {
        private const float HalfVibrationScale = 0.5f;
        private const float SampleLowMotor = 0.8f;
        private const float SampleHighMotor = 0.4f;
        private const float OverRangeMotor = 2.5f;
        private const float NegativeMotor = -0.5f;

        private readonly List<InputDevice> _addedDevices = new();

        [TearDown]
        public void TearDown()
        {
            OnScreenDevicePool.ResetStaticState();

            for (var i = _addedDevices.Count - 1; i >= 0; i--)
            {
                var device = _addedDevices[i];
                if (device.added)
                    InputSystem.RemoveDevice(device);
            }

            _addedDevices.Clear();
        }

        [Test]
        public void AssignedMode_WithZeroPairedDevices_MaintainsNonNullEmptyAssetDevicesArray()
        {
            var gamepad = AddTrackedDevice<Gamepad>();
            using var master = new TestInputMaster();
            using var service = InputService.FromAsset(master.Asset).WithDeviceMode(InputDeviceMode.Assigned).Build();

            Assert.That(service.Devices.Mode, Is.EqualTo(InputDeviceMode.Assigned));
            Assert.That(service.Devices.AssignedDevices, Is.Empty);
            Assert.That(service.Asset.devices.HasValue, Is.True);
            Assert.That(service.Asset.devices!.Value.Count, Is.EqualTo(0));

            service.Devices.PairDevice(gamepad);
            Assert.That(service.Devices.AssignedDevices, Has.Count.EqualTo(1));
            Assert.That(service.Asset.devices.HasValue, Is.True);
            Assert.That(service.Asset.devices!.Value.Count, Is.EqualTo(1));

            service.Devices.UnpairDevice(gamepad);
            Assert.That(service.Devices.AssignedDevices, Is.Empty);
            Assert.That(service.Asset.devices.HasValue, Is.True);
            Assert.That(service.Asset.devices!.Value.Count, Is.EqualTo(0));

            service.Devices.PairDevice(gamepad);
            service.Devices.UnpairAllDevices();
            Assert.That(service.Devices.AssignedDevices, Is.Empty);
            Assert.That(service.Asset.devices.HasValue, Is.True);
            Assert.That(service.Asset.devices!.Value.Count, Is.EqualTo(0));
        }

        [Test]
        public void ModeSwitching_BetweenAnyDeviceAndAssigned_UpdatesAssetDevicesAndRebindFilter()
        {
            var padA = AddTrackedDevice<Gamepad>();
            var padB = AddTrackedDevice<Gamepad>();
            using var master = new TestInputMaster();
            using var service = new InputService(master.Asset);

            Assert.That(service.Devices.Mode, Is.EqualTo(InputDeviceMode.AnyDevice));
            Assert.That(service.Devices.IsDeviceAllowedForRebind(padA), Is.True);
            Assert.That(service.Devices.IsDeviceAllowedForRebind(padB), Is.True);

            var changedCount = 0;
            service.Devices.AssignedDevicesChanged += () => changedCount++;

            service.Devices.PairDevice(padA);
            Assert.That(service.Devices.Mode, Is.EqualTo(InputDeviceMode.Assigned));
            Assert.That(service.Devices.IsDeviceAllowedForRebind(padA), Is.True);
            Assert.That(service.Devices.IsDeviceAllowedForRebind(padB), Is.False);
            Assert.That(changedCount, Is.EqualTo(1));

            service.Devices.UseAnyDevice();
            Assert.That(service.Devices.Mode, Is.EqualTo(InputDeviceMode.AnyDevice));
            Assert.That(service.Devices.AssignedDevices, Is.Empty);
            Assert.That(service.Asset.devices.HasValue, Is.False);
            Assert.That(service.Devices.IsDeviceAllowedForRebind(padB), Is.True);
            Assert.That(changedCount, Is.EqualTo(2));
        }

        [Test]
        public void SessionManagedService_RejectsDirectDevicePairingMutations()
        {
            var gamepad = AddTrackedDevice<Gamepad>();
            using var master = new TestInputMaster();
            using var service = InputService
                .FromTemplate(master.Asset)
                .AsSessionManaged()
                .WithDeviceMode(InputDeviceMode.Assigned)
                .Build();

            Assert.Throws<InvalidOperationException>(() => service.Devices.PairDevice(gamepad));
            Assert.Throws<InvalidOperationException>(() => service.Devices.PairDevices(new InputDevice[] { gamepad }));
            Assert.Throws<InvalidOperationException>(() => service.Devices.UnpairDevice(gamepad));
            Assert.Throws<InvalidOperationException>(() => service.Devices.UnpairAllDevices());
            Assert.Throws<InvalidOperationException>(() => service.Devices.UseAnyDevice());
        }

        [Test]
        public void DefaultInputDeviceFamilyResolver_ResolvesStandardAndOnScreenLayouts()
        {
            var resolver = DefaultInputDeviceFamilyResolver.Instance;

            var keyboard = AddTrackedDevice<Keyboard>();
            var mouse = AddTrackedDevice<Mouse>();
            var touchscreen = AddTrackedDevice<Touchscreen>();
            var genericGamepad = AddTrackedDevice<Gamepad>();
            var xbox = AddTrackedDeviceByLayout("XInputController");
            var dualShock = AddTrackedDeviceByLayout("DualShockGamepad");
            var dualSense = AddTrackedDeviceByLayout("DualSenseGamepadHID");
            var switchPro = AddTrackedDeviceByLayout("SwitchProControllerHID");
            var acquired = OnScreenDevicePool.AcquireVector2Control("<Gamepad>/leftStick");

            try
            {
                Assert.That(resolver.Resolve(keyboard), Is.EqualTo(InputDeviceFamily.KeyboardMouse));
                Assert.That(resolver.Resolve(mouse), Is.EqualTo(InputDeviceFamily.KeyboardMouse));
                Assert.That(resolver.Resolve(touchscreen), Is.EqualTo(InputDeviceFamily.Touch));
                Assert.That(resolver.Resolve(genericGamepad), Is.EqualTo(InputDeviceFamily.GenericGamepad));
                Assert.That(resolver.Resolve(xbox), Is.EqualTo(InputDeviceFamily.Xbox));
                Assert.That(resolver.Resolve(dualShock), Is.EqualTo(InputDeviceFamily.PlayStation));
                Assert.That(resolver.Resolve(dualSense), Is.EqualTo(InputDeviceFamily.PlayStation));
                Assert.That(resolver.Resolve(switchPro), Is.EqualTo(InputDeviceFamily.NintendoSwitch));
                Assert.That(resolver.Resolve(acquired.Device), Is.EqualTo(InputDeviceFamily.Touch));
            }
            finally
            {
                OnScreenDevicePool.Release(acquired.LayoutName, acquired.Device);
            }
        }

        [Test]
        public void OnScreenDevicePool_IsOnScreenDevice_DistinguishesVirtualAndPhysicalDevices()
        {
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(null), Is.False);

            var physicalGamepad = AddTrackedDevice<Gamepad>();
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(physicalGamepad), Is.False);

            var acquired = OnScreenDevicePool.AcquireVector2Control("<Gamepad>/leftStick");
            try
            {
                Assert.That(OnScreenDevicePool.IsOnScreenDevice(acquired.Device), Is.True);
            }
            finally
            {
                OnScreenDevicePool.Release(acquired.LayoutName, acquired.Device);
            }

            var taggedGamepad = AddTrackedDevice<Gamepad>();
            InputSystem.AddDeviceUsage(taggedGamepad, OnScreenDevicePool.OnScreenDeviceUsage);
            Assert.That(OnScreenDevicePool.IsOnScreenDevice(taggedGamepad), Is.True);
        }

        [Test]
        public void Haptics_ClampsRespectsAdjustmentsAndHandlesRemovedDeviceSafely()
        {
            InputSystem.RegisterLayout<RecordingRumbleDevice>();
            var rumbleDevice = AddTrackedDevice<RecordingRumbleDevice>();
            using var master = new TestInputMaster();
            using var service = InputService
                .FromAsset(master.Asset)
                .WithDeviceMode(InputDeviceMode.Assigned)
                .WithInitialDevices(new InputDevice[] { rumbleDevice })
                .Build();

            service.Devices.SetMotorSpeeds(OverRangeMotor, NegativeMotor);
            Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(rumbleDevice.LastHighFrequency, Is.EqualTo(0f).Within(0.0001f));

            service.Devices.SetMotorSpeeds(float.NaN, float.PositiveInfinity);
            Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rumbleDevice.LastHighFrequency, Is.EqualTo(1f).Within(0.0001f));

            service.Adjustments.VibrationScale = HalfVibrationScale;
            service.Devices.SetMotorSpeeds(SampleLowMotor, SampleHighMotor);
            Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(SampleLowMotor * HalfVibrationScale).Within(0.0001f));
            Assert.That(
                rumbleDevice.LastHighFrequency,
                Is.EqualTo(SampleHighMotor * HalfVibrationScale).Within(0.0001f)
            );

            // Suppress 中は停止する
            using (service.Suppress())
            {
                Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(0f).Within(0.0001f));
                Assert.That(rumbleDevice.LastHighFrequency, Is.EqualTo(0f).Within(0.0001f));
            }

            // VibrationEnabled = false で即座にハプティクスが停止し、以降の出力も 0 になる
            service.Devices.SetMotorSpeeds(SampleLowMotor, SampleHighMotor);
            Assert.That(rumbleDevice.LastLowFrequency, Is.GreaterThan(0f));
            service.Adjustments.VibrationEnabled = false;
            Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rumbleDevice.LastHighFrequency, Is.EqualTo(0f).Within(0.0001f));

            service.Devices.SetMotorSpeeds(SampleLowMotor, SampleHighMotor);
            Assert.That(rumbleDevice.LastLowFrequency, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(rumbleDevice.LastHighFrequency, Is.EqualTo(0f).Within(0.0001f));

            service.Devices.StopHaptics();

            InputSystem.RemoveDevice(rumbleDevice);
            Assert.DoesNotThrow(() => service.Devices.SetMotorSpeeds(SampleLowMotor, SampleHighMotor));
            Assert.DoesNotThrow(() => service.Devices.StopHaptics());
        }

        private sealed class RecordingRumbleDevice : Gamepad, UnityEngine.InputSystem.Haptics.IDualMotorRumble
        {
            public float LastLowFrequency { get; private set; }
            public float LastHighFrequency { get; private set; }
            public int SetMotorSpeedsCount { get; private set; }
            public int ResetCount { get; private set; }

            public new void SetMotorSpeeds(float lowFrequency, float highFrequency)
            {
                LastLowFrequency = lowFrequency;
                LastHighFrequency = highFrequency;
                SetMotorSpeedsCount++;
            }

            public new void PauseHaptics() { }

            public new void ResumeHaptics() { }

            public new void ResetHaptics()
            {
                LastLowFrequency = 0f;
                LastHighFrequency = 0f;
                ResetCount++;
            }
        }

        private TDevice AddTrackedDevice<TDevice>()
            where TDevice : InputDevice
        {
            var device = InputSystem.AddDevice<TDevice>();
            _addedDevices.Add(device);
            return device;
        }

        private InputDevice AddTrackedDeviceByLayout(string layoutName)
        {
            var device = InputSystem.AddDevice(layoutName);
            Assert.That(device, Is.Not.Null, $"レイアウト '{layoutName}' のデバイス生成に失敗しました。");
            _addedDevices.Add(device!);
            return device!;
        }
    }
}
