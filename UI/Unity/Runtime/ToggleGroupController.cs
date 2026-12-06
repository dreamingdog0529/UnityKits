using System;
using System.Collections.Generic;
using R3;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public sealed class ToggleGroupController : IDisposable
    {
        private readonly List<Toggle> _members = new();
        private readonly Dictionary<Toggle, EventCallback<ChangeEvent<bool>>> _callbacks = new();
        private readonly ReactiveProperty<Toggle?> _selectedToggle = new(null);
        private bool _allowEmptySelection;
        private bool _suppressCallbacks;
        private bool _disposed;

        public ToggleGroupController(bool allowEmptySelection = false)
        {
            _allowEmptySelection = allowEmptySelection;
        }

        public ReadOnlyReactiveProperty<Toggle?> SelectedToggle => _selectedToggle;

        public IReadOnlyList<Toggle> Members => _members;

        public bool AllowEmptySelection
        {
            get => _allowEmptySelection;
            set => _allowEmptySelection = value;
        }

        public void Add(Toggle toggle)
        {
            ThrowIfDisposed();
            if (toggle is null)
                throw new ArgumentNullException(nameof(toggle));
            if (_callbacks.ContainsKey(toggle))
                return;

            _members.Add(toggle);
            EventCallback<ChangeEvent<bool>> callback = evt => OnToggleChanged(toggle, evt.newValue);
            _callbacks.Add(toggle, callback);
            toggle.RegisterValueChangedCallback(callback);

            if (toggle.value)
            {
                if (_selectedToggle.Value is null)
                    _selectedToggle.Value = toggle;
                else
                    SetToggleWithoutCallback(toggle, false);
            }
        }

        public bool Remove(Toggle toggle)
        {
            if (toggle is null || !_callbacks.TryGetValue(toggle, out var callback))
                return false;

            toggle.UnregisterValueChangedCallback(callback);
            _callbacks.Remove(toggle);
            _members.Remove(toggle);

            if (_selectedToggle.Value == toggle)
                _selectedToggle.Value = null;

            return true;
        }

        public bool Select(Toggle toggle)
        {
            ThrowIfDisposed();
            if (toggle is null)
                throw new ArgumentNullException(nameof(toggle));
            if (!_callbacks.ContainsKey(toggle))
                return false;

            ApplySelection(toggle);
            return true;
        }

        public bool ClearSelection()
        {
            ThrowIfDisposed();
            if (!_allowEmptySelection && _selectedToggle.Value is not null)
                return false;

            ApplySelection(null);
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var pair in _callbacks)
            {
                pair.Key.UnregisterValueChangedCallback(pair.Value);
            }

            _callbacks.Clear();
            _members.Clear();
            _selectedToggle.Dispose();
        }

        private void OnToggleChanged(Toggle toggle, bool isOn)
        {
            if (_suppressCallbacks || _disposed)
                return;

            if (isOn)
            {
                ApplySelection(toggle);
                return;
            }

            if (_selectedToggle.Value == toggle)
            {
                if (_allowEmptySelection)
                    _selectedToggle.Value = null;
                else
                    SetToggleWithoutCallback(toggle, true);
            }
        }

        private void ApplySelection(Toggle? target)
        {
            _suppressCallbacks = true;
            try
            {
                for (var i = 0; i < _members.Count; i++)
                {
                    var member = _members[i];
                    var shouldBeOn = member == target;
                    if (member.value != shouldBeOn)
                        member.SetValueWithoutNotify(shouldBeOn);
                }

                _selectedToggle.Value = target;
            }
            finally
            {
                _suppressCallbacks = false;
            }
        }

        private void SetToggleWithoutCallback(Toggle toggle, bool value)
        {
            _suppressCallbacks = true;
            try
            {
                toggle.SetValueWithoutNotify(value);
            }
            finally
            {
                _suppressCallbacks = false;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(ToggleGroupController));
        }
    }
}
