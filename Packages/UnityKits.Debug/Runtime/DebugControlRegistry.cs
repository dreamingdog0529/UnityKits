using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace UnityKits.Debug
{
    // 呼び出しはメインスレッドで行われる前提とし、ロックによる同期は行わない
    public sealed class DebugControlRegistry
    {
        private readonly Dictionary<string, DebugControl> _controlsById = new(StringComparer.Ordinal);
        private IReadOnlyList<DebugControl>? _sortedCache;

        public IDisposable Register(DebugControl control)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            if (_controlsById.ContainsKey(control.Id))
            {
                throw new ArgumentException($"A debug control with id '{control.Id}' is already registered.", nameof(control));
            }

            _controlsById.Add(control.Id, control);
            _sortedCache = null;
            return new Registration(this, control);
        }

        public bool TryGet(string id, [NotNullWhen(true)] out DebugControl? control)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            return _controlsById.TryGetValue(id, out control);
        }

        public IReadOnlyList<DebugControl> Controls
        {
            get
            {
                _sortedCache ??= BuildSortedCache();
                return _sortedCache;
            }
        }

        public IReadOnlyList<DebugControlSnapshot> CaptureSnapshots()
        {
            var controls = Controls;
            if (controls.Count == 0)
                return Array.Empty<DebugControlSnapshot>();

            var snapshots = new DebugControlSnapshot[controls.Count];
            for (var i = 0; i < controls.Count; i++)
            {
                snapshots[i] = controls[i].CaptureSnapshot();
            }

            return Array.AsReadOnly(snapshots);
        }

        public DebugControlResult Invoke(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            if (!_controlsById.TryGetValue(id, out var control))
            {
                return DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");
            }

            if (control is not IDebugInvokable invokable)
            {
                return DebugControlResult.Fail(DebugControlError.OperationNotSupported, $"Control '{id}' does not support invoke.");
            }

            return invokable.Invoke();
        }

        public DebugControlResult SetValue(string id, JsonElement value)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            if (!_controlsById.TryGetValue(id, out var control))
            {
                return DebugControlResult.Fail(DebugControlError.NotFound, $"Control '{id}' is not registered.");
            }

            if (control is not IDebugValueControl valueControl)
            {
                return DebugControlResult.Fail(DebugControlError.OperationNotSupported, $"Control '{id}' does not support setValue.");
            }

            return valueControl.SetValue(value);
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
                _registry?.Unregister(_control);
                _registry = null;
            }
        }
    }
}
