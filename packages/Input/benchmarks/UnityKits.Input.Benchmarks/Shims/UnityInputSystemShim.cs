using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace UnityEngine
{
    public struct Vector2
    {
        public float x;
        public float y;

        public Vector2(float x, float y)
        {
            this.x = x;
            this.y = y;
        }

        public float sqrMagnitude => x * x + y * y;

        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.x - b.x, a.y - b.y);
    }

    public static class Mathf
    {
        public static float Abs(float f) => MathF.Abs(f);

        public static float Sqrt(float f) => MathF.Sqrt(f);

        public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
    }

    public class Object
    {
        public static T Instantiate<T>(T original)
            where T : Object => original;

        public static void Destroy(Object obj) { }

        public static void DestroyImmediate(Object obj) { }
    }

    public static class Application
    {
        public static bool isPlaying => true;
        public static bool isBatchMode => false;

        public static event Action<bool>? focusChanged
        {
            add { }
            remove { }
        }
    }

    public static class SystemInfo
    {
        public static Rendering.GraphicsDeviceType graphicsDeviceType => Rendering.GraphicsDeviceType.Null;
    }

    namespace Rendering
    {
        public enum GraphicsDeviceType
        {
            Null = 4,
        }
    }

    public static class JsonUtility
    {
        public static string ToJson(object obj) => string.Empty;

        public static T? FromJson<T>(string json) => default;
    }

    public static class Debug
    {
        public static void LogException(Exception exception) { }
    }

    public static class PlayerPrefs
    {
        private static readonly Dictionary<string, string> _values = new();

        public static bool HasKey(string key) => _values.ContainsKey(key);

        public static string GetString(string key) => _values.TryGetValue(key, out var value) ? value : string.Empty;

        public static void SetString(string key, string value) => _values[key] = value;

        public static void DeleteKey(string key) => _values.Remove(key);

        public static void Save() { }
    }
}

namespace UnityEngine.InputSystem
{
    using UnityEngine;

    public static class InputSystem
    {
        public static event Action? onBeforeUpdate;

        public static event Action? onAfterUpdate
        {
            add { }
            remove { }
        }

        public static event Action<LowLevel.InputEventPtr, InputDevice>? onEvent
        {
            add { }
            remove { }
        }

        public static InputSettings? settings { get; } = new();

        public static Utilities.ReadOnlyArray<InputDevice> devices { get; } = new(Array.Empty<InputDevice>());

        public static Utilities.IObservable<InputControl> onAnyButtonPress { get; } = new DummyControlObservable();

        public static void AdvanceUpdateStep() => onBeforeUpdate?.Invoke();

        public static bool IsFirstLayoutBasedOnSecond(string firstLayoutName, string secondLayoutName) =>
            string.Equals(firstLayoutName, secondLayoutName, StringComparison.OrdinalIgnoreCase);

        private sealed class DummyControlObservable : Utilities.IObservable<InputControl>
        {
            public IDisposable Subscribe(IObserver<InputControl> observer) => DummyDisposable.Instance;
        }

        private sealed class DummyDisposable : IDisposable
        {
            internal static readonly DummyDisposable Instance = new();

            public void Dispose() { }
        }
    }

    public sealed class InputSettings
    {
        public float defaultDeadzoneMin { get; set; } = 0.125f;
        public float defaultDeadzoneMax { get; set; } = 0.925f;
    }

    public class InputControl
    {
        public string path { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
        public InputDevice device { get; set; } = null!;
        public InputControl? parent { get; set; }
        public bool noisy { get; set; }
        public bool synthetic { get; set; }
    }

    public class InputControl<TValue> : InputControl
        where TValue : struct
    {
        public TValue ReadValue() => default;

        public TValue ReadValueFromEvent(LowLevel.InputEventPtr eventPtr) => default;

        public bool ReadValueFromEvent(LowLevel.InputEventPtr eventPtr, out TValue value)
        {
            value = default;
            return false;
        }
    }

    public class InputDevice : InputControl
    {
        public const int InvalidDeviceId = 0;

        public int deviceId { get; set; }
        public bool added { get; set; } = true;
        public string layout { get; set; } = string.Empty;
        public Utilities.ReadOnlyArray<InputControl> allControls { get; } = new(Array.Empty<InputControl>());
    }

    public class Keyboard : InputDevice { }

    public class Pointer : InputDevice
    {
        public Controls.DeltaControl? delta { get; set; }
        public Controls.Vector2Control? position { get; set; }
    }

    public class Mouse : Pointer
    {
        public Controls.DeltaControl? scroll { get; set; }
    }

    public class Touchscreen : Pointer { }

    public class Gamepad : InputDevice, Haptics.IDualMotorRumble
    {
        public static Gamepad? current { get; set; }

        public void SetMotorSpeeds(float lowFrequency, float highFrequency) { }

        public void PauseHaptics() { }

        public void ResumeHaptics() { }

        public void ResetHaptics() { }
    }

    public static class InputControlExtensions
    {
        public static bool HasValueChangeInEvent(this InputControl control, LowLevel.InputEventPtr eventPtr) => false;
    }

    public static class InputControlPath
    {
        [Flags]
        public enum HumanReadableStringOptions
        {
            None = 0,
            OmitDevice = 1 << 1,
        }

        public static bool Matches(string expected, InputControl control) => false;

        public static bool MatchesPrefix(string expected, InputControl control) => false;

        public static string ToHumanReadableString(
            string path,
            out string? deviceLayoutName,
            out string? controlPath,
            HumanReadableStringOptions options = HumanReadableStringOptions.None
        )
        {
            deviceLayoutName = null;
            controlPath = path;
            return path;
        }
    }

    public struct InputBinding
    {
        public string name { get; set; }
        public string path { get; set; }
        public string? overridePath { get; set; }
        public string effectivePath => overridePath ?? path;
        public string groups { get; set; }
        public bool isComposite { get; set; }
        public bool isPartOfComposite { get; set; }
    }

    public struct InputControlScheme
    {
        public struct DeviceRequirement
        {
            public string controlPath { get; set; }
        }

        public string name { get; set; }
        public string bindingGroup { get; set; }
        public IReadOnlyList<DeviceRequirement> deviceRequirements { get; set; }

        public bool SupportsDevice(InputDevice device) => false;
    }

    public sealed class InputActionAsset : Object, IEnumerable<InputAction>
    {
        private readonly List<InputActionMap> _maps = new();

        public Utilities.ReadOnlyArray<InputDevice>? devices { get; set; }

        public IReadOnlyList<InputActionMap> actionMaps => _maps;

        public IReadOnlyList<InputControlScheme> controlSchemes { get; } = Array.Empty<InputControlScheme>();

        public InputActionMap AddMap(string name)
        {
            var map = new InputActionMap(this, name);
            _maps.Add(map);
            return map;
        }

        public InputActionMap? FindActionMap(string name, bool throwIfNotFound = false)
        {
            for (var i = 0; i < _maps.Count; i++)
            {
                if (string.Equals(_maps[i].name, name, StringComparison.OrdinalIgnoreCase))
                    return _maps[i];
            }

            if (throwIfNotFound)
                throw new ArgumentException($"Map not found: {name}", nameof(name));

            return null;
        }

        public void Disable()
        {
            for (var i = 0; i < _maps.Count; i++)
            {
                _maps[i].Disable();
            }
        }

        public void LoadBindingOverridesFromJson(string json) { }

        public string SaveBindingOverridesAsJson() => string.Empty;

        public void RemoveAllBindingOverrides() { }

        public IEnumerator<InputAction> GetEnumerator()
        {
            for (var i = 0; i < _maps.Count; i++)
            {
                var actions = _maps[i].actions;
                for (var j = 0; j < actions.Count; j++)
                {
                    yield return actions[j];
                }
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class InputActionMap
    {
        private readonly List<InputAction> _actions = new();

        internal InputActionMap(InputActionAsset asset, string name)
        {
            this.asset = asset;
            this.name = name;
        }

        public InputActionAsset asset { get; }
        public string name { get; }
        public bool enabled { get; private set; }
        public IReadOnlyList<InputAction> actions => _actions;

        public InputAction AddAction(string actionName)
        {
            var action = new InputAction(this, actionName);
            _actions.Add(action);
            return action;
        }

        public InputAction? FindAction(string actionName, bool throwIfNotFound = false)
        {
            for (var i = 0; i < _actions.Count; i++)
            {
                if (string.Equals(_actions[i].name, actionName, StringComparison.OrdinalIgnoreCase))
                    return _actions[i];
            }

            if (throwIfNotFound)
                throw new ArgumentException($"Action not found: {actionName}", nameof(actionName));

            return null;
        }

        public void Enable() => enabled = true;

        public void Disable() => enabled = false;
    }

    public sealed class InputAction
    {
        private readonly List<InputBinding> _bindings = new();
        private Vector2 _vector2Value;
        private bool _pressed;
        private bool _pressedThisFrame;
        private bool _releasedThisFrame;
        private bool _performedThisFrame;

        internal InputAction(InputActionMap map, string actionName)
        {
            actionMap = map;
            name = actionName;
        }

        public string name { get; }
        public InputActionMap? actionMap { get; }
        public bool enabled => actionMap?.enabled ?? false;
        public InputControl? activeControl => null;
        public Type? activeValueType => typeof(Vector2);
        public Utilities.ReadOnlyArray<InputBinding> bindings => new(_bindings.ToArray());

        public event Action<CallbackContext>? started
        {
            add { }
            remove { }
        }

        public event Action<CallbackContext>? performed
        {
            add { }
            remove { }
        }

        public event Action<CallbackContext>? canceled
        {
            add { }
            remove { }
        }

        public void SetBenchmarkState(
            Vector2 value,
            bool pressed,
            bool pressedThisFrame,
            bool releasedThisFrame,
            bool performedThisFrame
        )
        {
            _vector2Value = value;
            _pressed = pressed;
            _pressedThisFrame = pressedThisFrame;
            _releasedThisFrame = releasedThisFrame;
            _performedThisFrame = performedThisFrame;
        }

        public void Enable() { }

        public void Disable() { }

        public void RemoveBindingOverride(int bindingIndex) { }

        public void RemoveAllBindingOverrides() { }

        public void ApplyBindingOverride(int bindingIndex, string path) { }

        // ベンチマークで生 InputAction 呼び出しが定数畳み込みされないよう、Unity ランタイム側の非インライン呼び出し境界を再現する
        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool IsPressed() => _pressed;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool WasPressedThisFrame() => _pressedThisFrame;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool WasReleasedThisFrame() => _releasedThisFrame;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public bool WasPerformedThisFrame() => _performedThisFrame;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public TValue ReadValue<TValue>()
            where TValue : struct
        {
            if (typeof(TValue) == typeof(Vector2))
                return Unsafe.As<Vector2, TValue>(ref _vector2Value);

            return default;
        }

        public struct CallbackContext
        {
            public InputControl? control => null;

            public TValue ReadValue<TValue>()
                where TValue : struct => default;
        }
    }

    public static class InputActionRebindingExtensions
    {
        public static RebindingOperation PerformInteractiveRebinding(this InputAction action, int bindingIndex = -1) =>
            new();

        public static string GetBindingDisplayString(
            this InputAction action,
            int bindingIndex,
            out string? deviceLayoutName,
            out string? controlPath
        )
        {
            deviceLayoutName = null;
            controlPath = null;
            return string.Empty;
        }

        public sealed class RebindingOperation : IDisposable
        {
            public InputControl? selectedControl { get; }

            public IReadOnlyList<InputControl> candidates { get; } = Array.Empty<InputControl>();

            public RebindingOperation WithControlsExcluding(string path) => this;

            public RebindingOperation WithCancelingThrough(string path) => this;

            public RebindingOperation WithExpectedControlType(string layoutName) => this;

            public RebindingOperation OnMatchWaitForAnother(float seconds) => this;

            public RebindingOperation OnPotentialMatch(Action<RebindingOperation> callback) => this;

            public RebindingOperation OnCancel(Action<RebindingOperation> callback) => this;

            public RebindingOperation OnComplete(Action<RebindingOperation> callback) => this;

            public RebindingOperation RemoveCandidate(InputControl control) => this;

            public RebindingOperation Start() => this;

            public void Complete() { }

            public void Cancel() { }

            public void Dispose() { }
        }
    }
}

namespace UnityEngine.InputSystem.LowLevel
{
    public static class InputState
    {
        public static double currentTime { get; set; }
    }

    public readonly struct InputEventPtr
    {
        public bool valid => false;
        public Utilities.FourCC type => default;
        public double time => 0.0;

        public bool IsA<TEvent>()
            where TEvent : struct => false;
    }

    public struct StateEvent
    {
        public const int Type = 0x53544154;
    }

    public struct DeltaStateEvent
    {
        public const int Type = 0x444C5441;
    }
}

namespace UnityEngine.InputSystem.Controls
{
    public class ButtonControl : InputControl<float>
    {
        public float pressPointOrDefault => 0.5f;
    }

    public class AxisControl : InputControl<float> { }

    public class StickControl : InputControl<UnityEngine.Vector2> { }

    public class Vector2Control : InputControl<UnityEngine.Vector2> { }

    public class DeltaControl : Vector2Control { }
}

namespace UnityEngine.InputSystem.Haptics
{
    public interface IHaptics
    {
        void PauseHaptics();
        void ResumeHaptics();
        void ResetHaptics();
    }

    public interface IDualMotorRumble : IHaptics
    {
        void SetMotorSpeeds(float lowFrequency, float highFrequency);
    }
}

namespace UnityEngine.InputSystem.Users
{
    using System;

    public enum InputUserChange
    {
        Added,
        Removed,
        DevicePaired,
        DeviceUnpaired,
        DeviceLost,
        DeviceRegained,
    }

    [Flags]
    public enum InputUserPairingOptions
    {
        None = 0,
        ForcePlatformUserAccountSelection = 1,
        ForceNoPlatformUserAccountSelection = 2,
        UnpairCurrentDevicesFromUser = 8,
    }

    public struct InputUser : IEquatable<InputUser>
    {
        public uint id { get; set; }
        public bool valid => id != 0;
        public Utilities.ReadOnlyArray<InputDevice> pairedDevices => new(Array.Empty<InputDevice>());
        public Utilities.ReadOnlyArray<InputDevice> lostDevices => new(Array.Empty<InputDevice>());

        public static event Action<InputUser, InputUserChange, InputDevice>? onChange
        {
            add { }
            remove { }
        }

        public static InputUser CreateUserWithoutPairedDevices() => new() { id = 1 };

        public static InputUser PerformPairingWithDevice(
            InputDevice device,
            InputUser user = default,
            InputUserPairingOptions options = InputUserPairingOptions.None
        ) => user;

        public void AssociateActionsWithUser(InputActionAsset? actions) { }

        public void UnpairDevice(InputDevice device) { }

        public void UnpairDevices() { }

        public void UnpairDevicesAndRemoveUser() { }

        public bool Equals(InputUser other) => id == other.id;

        public override bool Equals(object? obj) => obj is InputUser other && Equals(other);

        public override int GetHashCode() => id.GetHashCode();

        public static bool operator ==(InputUser left, InputUser right) => left.Equals(right);

        public static bool operator !=(InputUser left, InputUser right) => !left.Equals(right);
    }
}

namespace Unity.Collections.LowLevel.Unsafe
{
    using System.Runtime.CompilerServices;

    public static class UnsafeUtility
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static TTo As<TFrom, TTo>(ref TFrom from) => Unsafe.As<TFrom, TTo>(ref from);
    }
}

namespace UnityKits.Input.OnScreenControls
{
    using UnityEngine.InputSystem;

    internal static class OnScreenDevicePool
    {
        internal static bool IsOnScreenDevice(InputDevice? device) => false;
    }
}

namespace UnityEngine.InputSystem.Utilities
{
    using System;
    using System.Collections;
    using System.Collections.Generic;

    public readonly struct FourCC : IEquatable<FourCC>
    {
        private readonly int _code;

        public FourCC(int code) => _code = code;

        public bool Equals(FourCC other) => _code == other._code;

        public override bool Equals(object? obj) => obj is FourCC other && Equals(other);

        public override int GetHashCode() => _code;

        public static bool operator ==(FourCC left, FourCC right) => left._code == right._code;

        public static bool operator !=(FourCC left, FourCC right) => left._code != right._code;

        public static implicit operator FourCC(int code) => new(code);
    }

    public readonly struct ReadOnlyArray<TValue> : IReadOnlyList<TValue>
    {
        private readonly TValue[] _array;

        public ReadOnlyArray(TValue[]? array) => _array = array ?? Array.Empty<TValue>();

        public int Count => _array?.Length ?? 0;

        public TValue this[int index] => _array[index];

        public IEnumerator<TValue> GetEnumerator() =>
            ((IEnumerable<TValue>)(_array ?? Array.Empty<TValue>())).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public static implicit operator ReadOnlyArray<TValue>(TValue[] array) => new(array);
    }

    public interface IObservable<out T>
    {
        IDisposable Subscribe(IObserver<T> observer);
    }

    public static class Observable
    {
        public static IDisposable Call<TValue>(this IObservable<TValue> source, Action<TValue> action) =>
            DummyDisposable.Instance;

        private sealed class DummyDisposable : IDisposable
        {
            internal static readonly DummyDisposable Instance = new();

            public void Dispose() { }
        }
    }
}

namespace UnityEngine
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Threading;

    public readonly struct Awaitable
    {
        public static Awaitable NextFrameAsync(CancellationToken cancellationToken = default) => default;

        public Awaiter GetAwaiter() => default;

        public readonly struct Awaiter : ICriticalNotifyCompletion
        {
            public bool IsCompleted => true;

            public void GetResult() { }

            public void OnCompleted(Action continuation) => continuation();

            public void UnsafeOnCompleted(Action continuation) => continuation();
        }
    }
}
