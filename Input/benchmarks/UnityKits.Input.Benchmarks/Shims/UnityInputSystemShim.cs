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

        public static Utilities.IObservable<InputControl> onAnyButtonPress { get; } = new DummyControlObservable();

        public static void AdvanceUpdateStep() => onBeforeUpdate?.Invoke();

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

    public sealed class InputControl
    {
        public string path { get; set; } = string.Empty;
    }

    public static class InputControlPath
    {
        public static bool Matches(string expected, InputControl control) => false;

        public static bool MatchesPrefix(string expected, InputControl control) => false;
    }

    public struct InputBinding
    {
        public string path { get; set; }
        public string? overridePath { get; set; }
        public string effectivePath => overridePath ?? path;
        public string groups { get; set; }
        public bool isComposite { get; set; }
    }

    public struct InputControlScheme
    {
        public struct DeviceRequirement
        {
            public string controlPath { get; set; }
        }

        public string bindingGroup { get; set; }
        public IReadOnlyList<DeviceRequirement> deviceRequirements { get; set; }
    }

    public sealed class InputActionAsset : Object, IEnumerable<InputAction>
    {
        private readonly List<InputActionMap> _maps = new();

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
        public IReadOnlyList<InputBinding> bindings => _bindings;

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

        public void SetBenchmarkState(Vector2 value, bool pressed, bool pressedThisFrame, bool releasedThisFrame, bool performedThisFrame)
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
            public TValue ReadValue<TValue>()
                where TValue : struct => default;
        }
    }

    public static class InputActionRebindingExtensions
    {
        public static RebindingOperation PerformInteractiveRebinding(this InputAction action, int bindingIndex = -1) => new();

        public sealed class RebindingOperation : IDisposable
        {
            public RebindingOperation WithControlsExcluding(string path) => this;

            public RebindingOperation WithCancelingThrough(string path) => this;

            public RebindingOperation OnCancel(Action<RebindingOperation> callback) => this;

            public RebindingOperation OnComplete(Action<RebindingOperation> callback) => this;

            public RebindingOperation Start() => this;

            public void Cancel() { }

            public void Dispose() { }
        }
    }
}

namespace UnityEngine.InputSystem.Utilities
{
    public interface IObservable<out T>
    {
        IDisposable Subscribe(IObserver<T> observer);
    }

    public static class Observable
    {
        public static IDisposable Call<TValue>(this IObservable<TValue> source, Action<TValue> action) => DummyDisposable.Instance;

        private sealed class DummyDisposable : IDisposable
        {
            internal static readonly DummyDisposable Instance = new();

            public void Dispose() { }
        }
    }
}

namespace Cysharp.Threading.Tasks
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using System.Threading.Tasks;

    [AsyncMethodBuilder(typeof(UniTaskMethodBuilder<>))]
    public readonly struct UniTask<T>
    {
        private readonly Task<T> _task;

        internal UniTask(Task<T> task) => _task = task;

        public TaskAwaiter<T> GetAwaiter() => _task.GetAwaiter();
    }

    public struct UniTaskMethodBuilder<T>
    {
        private AsyncTaskMethodBuilder<T> _builder;

        public static UniTaskMethodBuilder<T> Create() => new() { _builder = AsyncTaskMethodBuilder<T>.Create() };

        public UniTask<T> Task => new(_builder.Task);

        public void Start<TStateMachine>(ref TStateMachine stateMachine)
            where TStateMachine : IAsyncStateMachine => _builder.Start(ref stateMachine);

        public void SetStateMachine(IAsyncStateMachine stateMachine) => _builder.SetStateMachine(stateMachine);

        public void SetResult(T result) => _builder.SetResult(result);

        public void SetException(Exception exception) => _builder.SetException(exception);

        public void AwaitOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : INotifyCompletion
            where TStateMachine : IAsyncStateMachine => _builder.AwaitOnCompleted(ref awaiter, ref stateMachine);

        public void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
            where TAwaiter : ICriticalNotifyCompletion
            where TStateMachine : IAsyncStateMachine => _builder.AwaitUnsafeOnCompleted(ref awaiter, ref stateMachine);
    }

    public enum PlayerLoopTiming
    {
        Update = 8,
    }

    public readonly struct YieldAwaitable
    {
        public Awaiter GetAwaiter() => default;

        public readonly struct Awaiter : ICriticalNotifyCompletion
        {
            public bool IsCompleted => true;

            public void GetResult() { }

            public void OnCompleted(Action continuation) => continuation();

            public void UnsafeOnCompleted(Action continuation) => continuation();
        }
    }

    public static class UniTask
    {
        public static UniTask<T> FromCanceled<T>(CancellationToken cancellationToken) => new(Task.FromCanceled<T>(cancellationToken));

        public static YieldAwaitable Yield(PlayerLoopTiming timing) => default;
    }

    public sealed class UniTaskCompletionSource<T>
    {
        private readonly TaskCompletionSource<T> _tcs = new();

        public UniTask<T> Task => new(_tcs.Task);

        public bool TrySetResult(T value) => _tcs.TrySetResult(value);

        public bool TrySetCanceled(CancellationToken cancellationToken = default) => _tcs.TrySetCanceled(cancellationToken);
    }
}
