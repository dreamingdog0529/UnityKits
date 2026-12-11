using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;

namespace UnityKits.Input.OnScreenControls
{
    internal static partial class OnScreenDevicePool
    {
        internal static readonly InternedString OnScreenDeviceUsage = new("OnScreen");

        private sealed class Entry
        {
            public Entry(InputDevice device)
            {
                Device = device;
            }

            public InputDevice Device { get; }

            public int RefCount { get; set; }
        }

        private static readonly Dictionary<string, Entry> Entries = new(StringComparer.OrdinalIgnoreCase);
        private static bool _deviceChangeHooked;

        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        [OnCodeUnloading]
        internal static void ResetStaticState()
        {
            if (_deviceChangeHooked)
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                _deviceChangeHooked = false;
            }

            if (Entries.Count == 0)
            {
                return;
            }

            var devices = new List<InputDevice>(Entries.Count);
            foreach (var entry in Entries.Values)
            {
                devices.Add(entry.Device);
            }

            Entries.Clear();

            foreach (var device in devices)
            {
                if (device.added)
                {
                    InputSystem.RemoveDevice(device);
                }
            }
        }

        public static (string LayoutName, InputDevice Device, InputControl<Vector2> Control) AcquireVector2Control(
            string controlPath
        )
        {
            if (string.IsNullOrWhiteSpace(controlPath))
            {
                throw new ArgumentException("controlPath を空にすることはできません。", nameof(controlPath));
            }

            var layoutName = InputControlPath.TryGetDeviceLayout(controlPath);
            if (string.IsNullOrEmpty(layoutName))
            {
                throw new ArgumentException(
                    $"controlPath '{controlPath}' にデバイスレイアウト名（例: <Gamepad>/leftStick）が含まれていません。",
                    nameof(controlPath)
                );
            }

            var device = AcquireDevice(layoutName);
            InputControl? control;
            try
            {
                EnsureDeviceChangeHook();
                control = InputControlPath.TryFindControl(device, controlPath);
            }
            catch
            {
                Release(layoutName, device);
                throw;
            }

            if (control is not InputControl<Vector2> vector2Control)
            {
                Release(layoutName, device);
                throw new ArgumentException(
                    $"controlPath '{controlPath}' に対応する Vector2 コントロールがデバイス '{layoutName}' 上に見つかりません。",
                    nameof(controlPath)
                );
            }

            return (layoutName, device, vector2Control);
        }

        public static void Release(string layoutName, InputDevice device)
        {
            if (!Entries.TryGetValue(layoutName, out var entry) || !ReferenceEquals(entry.Device, device))
            {
                return;
            }

            entry.RefCount--;
            if (entry.RefCount > 0)
            {
                return;
            }

            Entries.Remove(layoutName);
            if (Entries.Count == 0 && _deviceChangeHooked)
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                _deviceChangeHooked = false;
            }

            if (device.added)
            {
                InputSystem.RemoveDevice(device);
            }
        }

        internal static bool IsOnScreenDevice(InputDevice? device)
        {
            if (device is null)
            {
                return false;
            }

            foreach (var entry in Entries.Values)
            {
                if (ReferenceEquals(entry.Device, device))
                {
                    return true;
                }
            }

            var usages = device.usages;
            for (var i = 0; i < usages.Count; i++)
            {
                if (usages[i] == OnScreenDeviceUsage)
                {
                    return true;
                }
            }

            return false;
        }

        private static InputDevice AcquireDevice(string layoutName)
        {
            if (Entries.TryGetValue(layoutName, out var existing))
            {
                if (existing.Device.added)
                {
                    existing.RefCount++;
                    return existing.Device;
                }

                Entries.Remove(layoutName);
            }

            if (InputSystem.LoadLayout(layoutName) is null)
            {
                throw new ArgumentException(
                    $"Input System にデバイスレイアウト '{layoutName}' が登録されていません。",
                    nameof(layoutName)
                );
            }

            var device = InputSystem.AddDevice(layoutName, name: $"OnScreen{layoutName}");
            if (device is null)
            {
                throw new ArgumentException(
                    $"デバイスレイアウト '{layoutName}' の仮想デバイスを生成できませんでした。",
                    nameof(layoutName)
                );
            }

            InputSystem.AddDeviceUsage(device, OnScreenDeviceUsage);
            Entries[layoutName] = new Entry(device) { RefCount = 1 };
            return device;
        }

        private static void EnsureDeviceChangeHook()
        {
            if (_deviceChangeHooked)
            {
                return;
            }

            InputSystem.onDeviceChange += OnDeviceChange;
            _deviceChangeHooked = true;
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change != InputDeviceChange.Removed)
            {
                return;
            }

            string? removedKey = null;
            foreach (var pair in Entries)
            {
                if (ReferenceEquals(pair.Value.Device, device))
                {
                    removedKey = pair.Key;
                    break;
                }
            }

            if (removedKey is not null)
            {
                Entries.Remove(removedKey);
                if (Entries.Count == 0 && _deviceChangeHooked)
                {
                    InputSystem.onDeviceChange -= OnDeviceChange;
                    _deviceChangeHooked = false;
                }
            }
        }
    }
}
