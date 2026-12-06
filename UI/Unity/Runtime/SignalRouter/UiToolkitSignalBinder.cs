#if UNITYKITS_UI_SIGNALROUTER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;
using UnityEngine.UIElements;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Unity;

namespace UnityKits.UI.SignalRouter
{
    public sealed class UiToolkitSignalBinder : IDisposable
    {
        private const double WholeNumberStep = 1.0;

        private static readonly Action<ILogger, string, string, Exception?> _logOperationRefused = LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1, nameof(UiToolkitSignalBinder)), "Control '{ControlId}' refused operation: {Reason}");

        private readonly ControlCatalog _catalog;
        private readonly ILogger<UiToolkitSignalBinder> _logger;
        private readonly List<Binding> _bindings = new();
        private bool _disposed;

        public UiToolkitSignalBinder(ControlCatalog catalog, ILogger<UiToolkitSignalBinder>? logger = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _logger = logger ?? NullLogger<UiToolkitSignalBinder>.Instance;
        }

        public IDisposable BindButton(string id, Button target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            var control = new ButtonControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            binding.Track(_catalog.Register(control), static () => { });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggle(string id, Toggle target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            var control = new ToggleControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            EventCallback<ChangeEvent<bool>> callback = _ => binding.Refresh();
            target.RegisterValueChangedCallback(callback);
            binding.Track(_catalog.Register(control), () => target.UnregisterValueChangedCallback(callback));
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindSlider(string id, Slider target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            var control = new SliderControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            EventCallback<ChangeEvent<float>> callback = _ => binding.Refresh();
            target.RegisterValueChangedCallback(callback);
            binding.Track(_catalog.Register(control), () => target.UnregisterValueChangedCallback(callback));
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindSliderInt(string id, SliderInt target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            var control = new SliderIntControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            EventCallback<ChangeEvent<int>> callback = _ => binding.Refresh();
            target.RegisterValueChangedCallback(callback);
            binding.Track(_catalog.Register(control), () => target.UnregisterValueChangedCallback(callback));
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindRadioButtonGroup(string id, RadioButtonGroup target, IReadOnlyList<string> optionIds, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (optionIds is null)
                throw new ArgumentNullException(nameof(optionIds));
            if (optionIds.Count == 0)
                throw new ArgumentException("A radio button group binding requires at least one option.", nameof(optionIds));

            var copiedIds = new List<string>(optionIds.Count);
            var idSet = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < optionIds.Count; i++)
            {
                var optionId = optionIds[i];
                if (string.IsNullOrEmpty(optionId))
                    throw new ArgumentException("Option ids must be non-empty.", nameof(optionIds));
                if (!idSet.Add(optionId))
                    throw new ArgumentException("Option ids must be unique.", nameof(optionIds));

                copiedIds.Add(optionId);
            }

            var control = new RadioButtonGroupControl(id, target, copiedIds, label, _logger);
            var binding = new Binding(this, control);
            EventCallback<ChangeEvent<int>> callback = _ => binding.Refresh();
            target.RegisterValueChangedCallback(callback);
            binding.Track(_catalog.Register(control), () => target.UnregisterValueChangedCallback(callback));
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindDropdown(string id, DropdownField target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            var control = new DropdownControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            EventCallback<ChangeEvent<string>> callback = _ => binding.Refresh();
            target.RegisterValueChangedCallback(callback);
            binding.Track(_catalog.Register(control), () => target.UnregisterValueChangedCallback(callback));
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggleGroup(string id, ToggleGroupController target, IReadOnlyDictionary<string, Toggle> options, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (options is null)
                throw new ArgumentNullException(nameof(options));
            if (options.Count == 0)
                throw new ArgumentException("A toggle group binding requires at least one option.", nameof(options));

            var optionIds = new List<string>(options.Count);
            var optionsById = new Dictionary<string, Toggle>(options.Count, StringComparer.Ordinal);
            foreach (var pair in options)
            {
                if (string.IsNullOrEmpty(pair.Key))
                    throw new ArgumentException("Option ids must be non-empty.", nameof(options));
                if (pair.Value is null)
                    throw new ArgumentException("Option targets must not be null.", nameof(options));

                optionIds.Add(pair.Key);
                optionsById.Add(pair.Key, pair.Value);
            }

            var control = new ToggleGroupControl(id, target, optionIds, optionsById, label, _logger);
            var binding = new Binding(this, control);
            var selectionSubscription = target.SelectedToggle.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), selectionSubscription.Dispose);
            _bindings.Add(binding);
            return binding;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var binding in _bindings.ToArray())
            {
                binding.Dispose();
            }

            _bindings.Clear();
        }

        private void Release(Binding binding) => _bindings.Remove(binding);

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(UiToolkitSignalBinder));
        }

        private sealed class Binding : IDisposable
        {
            private readonly UiToolkitSignalBinder _owner;
            private readonly List<Action> _unsubscribers = new();
            private IDisposable? _registration;
            private bool _disposed;

            internal Binding(UiToolkitSignalBinder owner, IControl control)
            {
                _owner = owner;
                Control = control;
            }

            internal IControl Control { get; }

            internal void Track(IDisposable registration, Action unsubscribe)
            {
                _registration = registration;
                _unsubscribers.Add(unsubscribe);
            }

            internal void Refresh()
            {
                if (!_disposed)
                    _owner._catalog.Refresh(Control);
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                for (var i = 0; i < _unsubscribers.Count; i++)
                {
                    _unsubscribers[i]();
                }

                _unsubscribers.Clear();
                _registration?.Dispose();
                _registration = null;
                _owner.Release(this);
            }
        }

        private sealed class ButtonControl : ControlBase
        {
            private readonly Button _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ButtonControl(string id, Button target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                return new ControlDescriptor(Id, ControlKind.Button, ControlOperations.Invoke, AcceptsInput, label: _label);
            }

            public override bool TryInvoke(out string error)
            {
                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                using var evt = NavigationSubmitEvent.GetPooled();
                evt.target = _target;
                _target.SendEvent(evt);
                error = string.Empty;
                return true;
            }
        }

        private sealed class ToggleControl : ControlBase
        {
            private readonly Toggle _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ToggleControl(string id, Toggle target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                return new ControlDescriptor(Id, ControlKind.Toggle, ControlOperations.SetValue, AcceptsInput, FieldValue.Of(_target.value), _label);
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (value.Kind != FieldValueKind.Boolean)
                {
                    error = "Control '" + Id + "' requires a boolean value.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var requested = value.AsBoolean;
                _target.value = requested;
                if (_target.value != requested)
                {
                    error = "Control '" + Id + "' did not take the value: the selection group refused the change.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                error = string.Empty;
                return true;
            }
        }

        private sealed class SliderControl : ControlBase
        {
            private readonly Slider _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal SliderControl(string id, Slider target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                return new ControlDescriptor(Id, ControlKind.Slider, ControlOperations.SetValue, AcceptsInput, FieldValue.Of((double)_target.value), _label, CreateSpec());
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!CreateSpec().TryNormalize(value, out var normalized, out error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var requested = (float)normalized.AsFloat;
                _target.value = requested;
                if (_target.value != requested)
                {
                    error = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                error = string.Empty;
                return true;
            }

            private SliderSpec CreateSpec() => new(_target.lowValue, _target.highValue);
        }

        private sealed class SliderIntControl : ControlBase
        {
            private readonly SliderInt _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal SliderIntControl(string id, SliderInt target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                return new ControlDescriptor(Id, ControlKind.Slider, ControlOperations.SetValue, AcceptsInput, FieldValue.Of((double)_target.value), _label, CreateSpec());
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!CreateSpec().TryNormalize(value, out var normalized, out error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var requested = (int)Math.Round(normalized.AsFloat);
                _target.value = requested;
                if (_target.value != requested)
                {
                    error = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                error = string.Empty;
                return true;
            }

            private SliderSpec CreateSpec() => new(_target.lowValue, _target.highValue, WholeNumberStep);
        }

        private sealed class RadioButtonGroupControl : ControlBase
        {
            private readonly RadioButtonGroup _target;
            private readonly IReadOnlyList<string> _optionIds;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal RadioButtonGroupControl(string id, RadioButtonGroup target, IReadOnlyList<string> optionIds, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _optionIds = optionIds;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                FieldValue? current = _target.value >= 0 && _target.value < _optionIds.Count ? FieldValue.Of(_optionIds[_target.value]) : null;
                return new ControlDescriptor(Id, ControlKind.Select, ControlOperations.SetValue, AcceptsInput, current, _label, new SelectSpec(_optionIds));
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (value.Kind != FieldValueKind.String)
                {
                    error = "Control '" + Id + "' requires a string option id.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var optionId = value.AsString;
                var index = -1;
                for (var i = 0; i < _optionIds.Count; i++)
                {
                    if (string.Equals(_optionIds[i], optionId, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                {
                    error = "Control '" + Id + "' has no option with id '" + optionId + "'.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                _target.value = index;
                error = string.Empty;
                return true;
            }
        }

        private sealed class DropdownControl : ControlBase
        {
            private readonly DropdownField _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal DropdownControl(string id, DropdownField target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target.AcceptsInput();

            public override ControlDescriptor Describe()
            {
                var choices = _target.choices ?? new List<string>();
                FieldValue? current = string.IsNullOrEmpty(_target.value) ? null : FieldValue.Of(_target.value);
                return new ControlDescriptor(Id, ControlKind.Select, ControlOperations.SetValue, AcceptsInput, current, _label, new SelectSpec(choices));
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (value.Kind != FieldValueKind.String)
                {
                    error = "Control '" + Id + "' requires a string option id.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!AcceptsInput)
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var optionId = value.AsString;
                var choices = _target.choices;
                if (choices is null || !choices.Contains(optionId))
                {
                    error = "Control '" + Id + "' has no option with id '" + optionId + "'.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                _target.value = optionId;
                error = string.Empty;
                return true;
            }
        }

        private sealed class ToggleGroupControl : ControlBase
        {
            private readonly ToggleGroupController _target;
            private readonly IReadOnlyList<string> _optionIds;
            private readonly IReadOnlyDictionary<string, Toggle> _optionsById;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ToggleGroupControl(string id, ToggleGroupController target, IReadOnlyList<string> optionIds, IReadOnlyDictionary<string, Toggle> optionsById, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _optionIds = optionIds;
                _optionsById = optionsById;
                _label = label;
                _logger = logger;
            }

            public override ControlDescriptor Describe()
            {
                var interactable = HasAnyInteractableMember();
                FieldValue? value = null;
                var selected = _target.SelectedToggle.CurrentValue;
                if (selected is not null)
                {
                    for (var i = 0; i < _optionIds.Count; i++)
                    {
                        var optionId = _optionIds[i];
                        if (_optionsById[optionId] == selected)
                        {
                            value = FieldValue.Of(optionId);
                            break;
                        }
                    }
                }

                return new ControlDescriptor(Id, ControlKind.Select, ControlOperations.SetValue, interactable, value, _label, new SelectSpec(_optionIds));
            }

            public override bool TrySetValue(FieldValue value, out string error)
            {
                if (value.Kind != FieldValueKind.String)
                {
                    error = "Control '" + Id + "' requires a string option id.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                var optionId = value.AsString;
                if (!_optionsById.TryGetValue(optionId, out var toggle))
                {
                    error = "Control '" + Id + "' has no option with id '" + optionId + "'.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!ContainsMember(_target.Members, toggle))
                {
                    error = "Control '" + Id + "' option '" + optionId + "' is not an active member of the group.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                if (!toggle.AcceptsInput())
                {
                    error = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                _target.Select(toggle);
                error = string.Empty;
                return true;
            }

            private bool HasAnyInteractableMember()
            {
                for (var i = 0; i < _target.Members.Count; i++)
                {
                    if (_target.Members[i].AcceptsInput())
                        return true;
                }

                return false;
            }

            private static bool ContainsMember(IReadOnlyList<Toggle> members, Toggle target)
            {
                for (var i = 0; i < members.Count; i++)
                {
                    if (members[i] == target)
                        return true;
                }

                return false;
            }
        }
    }
}
#endif
