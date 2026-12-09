using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;

namespace UnityKits.Debug
{
    // 呼び出しはメインスレッドで行われる前提とし、ロックによる同期は行わない
    public sealed class DebugControlRegistry
    {
        private readonly Dictionary<string, DebugControl> _controlsById = new(StringComparer.Ordinal);
        private IReadOnlyList<DebugControl>? _sortedCache;

        public event Action<DebugControl>? ControlRegistered;

        public event Action<DebugControl>? ControlUnregistered;

        public event Action<DebugControlExecution>? ControlExecuted;

        public event Action? Changed;

        public int Count => _controlsById.Count;

        public IReadOnlyList<DebugControl> Controls
        {
            get
            {
                _sortedCache ??= BuildSortedCache();
                return _sortedCache;
            }
        }

        public bool Contains(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            return _controlsById.ContainsKey(id);
        }

        public IDisposable Register(DebugControl control)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            if (_controlsById.ContainsKey(control.Id))
            {
                throw new ArgumentException(
                    $"A debug control with id '{control.Id}' is already registered.",
                    nameof(control)
                );
            }

            _controlsById.Add(control.Id, control);
            _sortedCache = null;
            try
            {
                ControlRegistered?.Invoke(control);
                Changed?.Invoke();
            }
            catch
            {
                if (_controlsById.TryGetValue(control.Id, out var current) && ReferenceEquals(current, control))
                {
                    _controlsById.Remove(control.Id);
                    _sortedCache = null;
                }

                throw;
            }

            return new Registration(this, control);
        }

        public bool TryGet(string id, [NotNullWhen(true)] out DebugControl? control)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            return _controlsById.TryGetValue(id, out control);
        }

        public IReadOnlyList<DebugControlSnapshot> CaptureSnapshots()
        {
            var controls = Controls;
            if (controls.Count == 0)
                return Array.Empty<DebugControlSnapshot>();

            var snapshots = new DebugControlSnapshot[controls.Count];
            for (var i = 0; i < controls.Count; i++)
            {
                var control = controls[i];
                try
                {
                    snapshots[i] = control.CaptureSnapshot();
                }
                catch (Exception exception)
                {
                    snapshots[i] = new DebugControlSnapshot(
                        control.Id,
                        control.Label,
                        control.Kind,
                        isInteractable: false,
                        canInvoke: control is IDebugInvokable,
                        canSetValue: control is IDebugValueControl,
                        error: exception.Message
                    );
                }
            }

            return Array.AsReadOnly(snapshots);
        }

        public DebugControlResult Invoke(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            DebugControlKind? kind = null;
            DebugControlResult result;
            if (!_controlsById.TryGetValue(id, out var control))
            {
                result = DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");
            }
            else
            {
                kind = control.Kind;
                result = control is IDebugInvokable invokable
                    ? invokable.Invoke()
                    : DebugControlResult.Fail(
                        DebugControlError.OperationNotSupported,
                        $"Control '{id}' does not support invoke."
                    );
            }

            ControlExecuted?.Invoke(new DebugControlExecution(id, kind, DebugControlOperation.Invoke, result));
            return result;
        }

        public DebugControlResult SetValue(string id, JsonElement value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            DebugControlKind? kind = null;
            DebugControlResult result;
            if (!_controlsById.TryGetValue(id, out var control))
            {
                result = DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");
            }
            else
            {
                kind = control.Kind;
                result = control is IDebugValueControl valueControl
                    ? valueControl.SetValue(value)
                    : DebugControlResult.Fail(
                        DebugControlError.OperationNotSupported,
                        $"Control '{id}' does not support setValue."
                    );
            }

            ControlExecuted?.Invoke(new DebugControlExecution(id, kind, DebugControlOperation.SetValue, result, value));
            return result;
        }

        public DebugControlResult SetValue<T>(string id, T value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            JsonElement element;
            try
            {
                element = JsonSerializer.SerializeToElement(value);
            }
            catch (Exception ex) when (ex is ArgumentException or JsonException or NotSupportedException)
            {
                DebugControlKind? kind = null;
                DebugControlResult result;
                if (!_controlsById.TryGetValue(id, out var control))
                {
                    result = DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");
                }
                else
                {
                    kind = control.Kind;
                    result = DebugControlResult.Fail(DebugControlError.InvalidValue, ex.Message);
                }

                ControlExecuted?.Invoke(new DebugControlExecution(id, kind, DebugControlOperation.SetValue, result));
                return result;
            }

            return SetValue(id, element);
        }

        private IReadOnlyList<DebugControl> BuildSortedCache()
        {
            if (_controlsById.Count == 0)
                return Array.Empty<DebugControl>();

            var array = new DebugControl[_controlsById.Count];
            _controlsById.Values.CopyTo(array, 0);
            Array.Sort(array, static (a, b) => string.CompareOrdinal(a.Id, b.Id));
            return Array.AsReadOnly(array);
        }

        private void Unregister(DebugControl control)
        {
            // 解除後に同じ ID が別要素で再登録されていた場合は、そちらを消さない
            if (_controlsById.TryGetValue(control.Id, out var current) && ReferenceEquals(current, control))
            {
                _controlsById.Remove(control.Id);
                _sortedCache = null;
                ControlUnregistered?.Invoke(control);
                Changed?.Invoke();
            }
        }

        private sealed class Registration : IDisposable
        {
            private DebugControlRegistry? _registry;
            private readonly DebugControl _control;

            public Registration(DebugControlRegistry registry, DebugControl control)
            {
                _registry = registry;
                _control = control;
            }

            public void Dispose()
            {
                var registry = Interlocked.Exchange(ref _registry, null);
                registry?.Unregister(_control);
            }
        }
    }
}
