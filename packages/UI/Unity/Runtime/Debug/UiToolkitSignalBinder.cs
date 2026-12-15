#if UNITYKITS_UI_DEBUG
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine.UIElements;
using UnityKits.Debug.Signals;

namespace UnityKits.UI.Debug
{
    public sealed class UiToolkitSignalBinder : IDisposable
    {
        private const double WholeNumberStep = 1.0;

        private static readonly Action<ILogger, string, string, Exception?> _logOperationRefused = LoggerMessage.Define<
            string,
            string
        >(
            LogLevel.Warning,
            new EventId(1, nameof(UiToolkitSignalBinder)),
            "Control '{ControlId}' refused operation: {Reason}"
        );

        private readonly SignalHost _host;
        private readonly ILogger<UiToolkitSignalBinder> _logger;
        private readonly List<Binding> _bindings = new();
        private bool _disposed;

        public UiToolkitSignalBinder(SignalHost host, ILogger<UiToolkitSignalBinder>? logger = null)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _logger = logger ?? NullLogger<UiToolkitSignalBinder>.Instance;
        }

        public IDisposable BindButton(string id, Button target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            return Register(new ButtonNode(id, target, label, _logger));
        }

        public IDisposable BindToggle(string id, Toggle target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            return Register(new ToggleNode(id, target, label, _logger));
        }

        public IDisposable BindSlider(string id, Slider target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            return Register(new SliderNode(id, target, label, _logger));
        }

        public IDisposable BindSliderInt(string id, SliderInt target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            return Register(new SliderIntNode(id, target, label, _logger));
        }

        public IDisposable BindRadioButtonGroup(
            string id,
            RadioButtonGroup target,
            IReadOnlyList<string> optionIds,
            string? label = null
        )
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (optionIds is null)
                throw new ArgumentNullException(nameof(optionIds));

            var options = new SignalOptions(optionIds);
            return Register(new RadioButtonGroupNode(id, target, options, label, _logger));
        }

        public IDisposable BindDropdown(string id, DropdownField target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));

            return Register(new DropdownNode(id, target, label, _logger));
        }

        public IDisposable BindTextField(string id, TextField target, string? label = null)
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (target.isPasswordField)
                throw new ArgumentException("Masked TextField cannot be bound to SignalHost.", nameof(target));

            return Register(new TextFieldNode(id, target, label, _logger));
        }

        public IDisposable BindToggleButtonGroup(
            string id,
            ToggleButtonGroup target,
            IReadOnlyList<string> optionIds,
            string? label = null
        )
        {
            ThrowIfDisposed();
            if (target is null)
                throw new ArgumentNullException(nameof(target));
            if (optionIds is null)
                throw new ArgumentNullException(nameof(optionIds));

            var options = new SignalOptions(optionIds);
            return Register(new ToggleButtonGroupNode(id, target, options, label, _logger));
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

        private Binding Register(ISignalNode node)
        {
            var registration = _host.RegisterNode(node);
            var binding = new Binding(this, registration);
            _bindings.Add(binding);
            return binding;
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
            private IDisposable? _registration;
            private bool _disposed;

            internal Binding(UiToolkitSignalBinder owner, IDisposable registration)
            {
                _owner = owner;
                _registration = registration;
            }

            public void Dispose()
            {
                if (_disposed)
                    return;

                _disposed = true;
                _registration?.Dispose();
                _registration = null;
                _owner.Release(this);
            }
        }

        private sealed class ButtonNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.Invoke };
            private readonly Button _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ButtonNode(string id, Button target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new(Id, SignalNodeKind.Button, _target.AcceptsInput(), _actions, label: _label);

            protected override SignalResult OnInvoke()
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                using var evt = NavigationSubmitEvent.GetPooled();
                evt.target = _target;
                _target.SendEvent(evt);
                return SignalResult.Succeeded();
            }
        }

        private sealed class ToggleNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly Toggle _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ToggleNode(string id, Toggle target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new(
                    Id,
                    SignalNodeKind.Toggle,
                    _target.AcceptsInput(),
                    _actions,
                    SignalValue.From(_target.value),
                    _label
                );

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!value.TryGetBool(out var requested))
                {
                    var reason = "Control '" + Id + "' requires a boolean value.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                _target.value = requested;
                if (_target.value != requested)
                {
                    var reason = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("ValueRefused", reason);
                }

                return SignalResult.Succeeded();
            }
        }

        private sealed class SliderNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly Slider _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal SliderNode(string id, Slider target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new(
                    Id,
                    SignalNodeKind.Slider,
                    _target.AcceptsInput(),
                    _actions,
                    SignalValue.From((double)_target.value),
                    _label,
                    range: CreateRange()
                );

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!CreateRange().TryValidate(value, out var normalized, out var error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return SignalResult.Rejected("InvalidValue", error);
                }

                var requested = (float)normalized;
                _target.value = requested;
                if (_target.value != requested)
                {
                    var reason = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("ValueRefused", reason);
                }

                return SignalResult.Succeeded();
            }

            private SignalRange CreateRange() => new(_target.lowValue, _target.highValue);
        }

        private sealed class SliderIntNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly SliderInt _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal SliderIntNode(string id, SliderInt target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new(
                    Id,
                    SignalNodeKind.Slider,
                    _target.AcceptsInput(),
                    _actions,
                    SignalValue.From((double)_target.value),
                    _label,
                    range: CreateRange()
                );

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!CreateRange().TryValidate(value, out var normalized, out var error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return SignalResult.Rejected("InvalidValue", error);
                }

                var requested = (int)Math.Round(normalized);
                _target.value = requested;
                if (_target.value != requested)
                {
                    var reason = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("ValueRefused", reason);
                }

                return SignalResult.Succeeded();
            }

            private SignalRange CreateRange() => new(_target.lowValue, _target.highValue, WholeNumberStep);
        }

        private sealed class RadioButtonGroupNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly RadioButtonGroup _target;
            private readonly SignalOptions _options;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal RadioButtonGroupNode(
                string id,
                RadioButtonGroup target,
                SignalOptions options,
                string? label,
                ILogger<UiToolkitSignalBinder> logger
            )
                : base(id)
            {
                _target = target;
                _options = options;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var current =
                    _target.value >= 0 && _target.value < _options.Values.Count
                        ? SignalValue.From(_options.Values[_target.value])
                        : SignalValue.None;
                return new(
                    Id,
                    SignalNodeKind.Select,
                    _target.AcceptsInput(),
                    _actions,
                    current,
                    _label,
                    options: _options
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!_options.TryValidate(value, out var optionId, out var error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return SignalResult.Rejected("InvalidValue", error);
                }

                for (var i = 0; i < _options.Values.Count; i++)
                {
                    if (string.Equals(_options.Values[i], optionId, StringComparison.Ordinal))
                    {
                        _target.value = i;
                        return SignalResult.Succeeded();
                    }
                }

                return SignalResult.Rejected("InvalidValue", "Unknown option: " + optionId);
            }
        }

        private sealed class DropdownNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly DropdownField _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal DropdownNode(string id, DropdownField target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var choices = _target.choices;
                SignalOptions? options = null;
                if (choices is not null && choices.Count > 0)
                {
                    var distinct = new List<string>(choices.Count);
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < choices.Count; i++)
                    {
                        var choice = choices[i];
                        if (!string.IsNullOrWhiteSpace(choice) && seen.Add(choice))
                        {
                            distinct.Add(choice);
                        }
                    }

                    if (distinct.Count > 0)
                    {
                        options = new SignalOptions(distinct);
                    }
                }

                var current = string.IsNullOrEmpty(_target.value) ? SignalValue.None : SignalValue.From(_target.value);
                return new(
                    Id,
                    SignalNodeKind.Select,
                    _target.AcceptsInput(),
                    _actions,
                    current,
                    _label,
                    options: options
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!value.TryGetString(out var optionId))
                {
                    var reason = "Control '" + Id + "' requires a string option id.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                var choices = _target.choices;
                if (choices is null || !choices.Contains(optionId))
                {
                    var reason = "Control '" + Id + "' has no option with id '" + optionId + "'.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                _target.value = optionId;
                return SignalResult.Succeeded();
            }
        }

        private sealed class ToggleButtonGroupNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly ToggleButtonGroup _target;
            private readonly SignalOptions _options;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ToggleButtonGroupNode(
                string id,
                ToggleButtonGroup target,
                SignalOptions options,
                string? label,
                ILogger<UiToolkitSignalBinder> logger
            )
                : base(id)
            {
                _target = target;
                _options = options;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var state = _target.value;
                var current = SignalValue.None;
                if (state.length > 0)
                {
                    Span<int> buffer = stackalloc int[state.length];
                    var active = state.GetActiveOptions(buffer);
                    if (active.Length > 0 && active[0] >= 0 && active[0] < _options.Values.Count)
                        current = SignalValue.From(_options.Values[active[0]]);
                }

                return new(
                    Id,
                    SignalNodeKind.Select,
                    _target.AcceptsInput(),
                    _actions,
                    current,
                    _label,
                    options: _options
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!_options.TryValidate(value, out var optionId, out var error))
                {
                    _logOperationRefused(_logger, Id, error, null);
                    return SignalResult.Rejected("InvalidValue", error);
                }

                for (var i = 0; i < _options.Values.Count; i++)
                {
                    if (string.Equals(_options.Values[i], optionId, StringComparison.Ordinal))
                    {
                        var length = Math.Max(_target.value.length, _options.Values.Count);
                        var nextState = new ToggleButtonGroupState(0UL, length);
                        nextState[i] = true;
                        _target.value = nextState;
                        if (i >= _target.value.length || !_target.value[i])
                        {
                            var reason = "Control '" + Id + "' did not take the value.";
                            _logOperationRefused(_logger, Id, reason, null);
                            return SignalResult.Rejected("ValueRefused", reason);
                        }

                        return SignalResult.Succeeded();
                    }
                }

                return SignalResult.Rejected("InvalidValue", "Unknown option: " + optionId);
            }
        }

        private sealed class TextFieldNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly TextField _target;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal TextFieldNode(string id, TextField target, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                if (_target.isPasswordField)
                {
                    return new(Id, SignalNodeKind.Input, false, Array.Empty<string>(), SignalValue.None, _label);
                }

                return new(
                    Id,
                    SignalNodeKind.Input,
                    _target.AcceptsInput(),
                    _actions,
                    SignalValue.From(_target.value),
                    _label
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (_target.isPasswordField)
                {
                    var reason = "Control '" + Id + "' is masked and cannot be modified.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!value.TryGetString(out var requested))
                {
                    var reason = "Control '" + Id + "' requires a string value.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                _target.value = requested;
                return SignalResult.Succeeded();
            }
        }
    }
}
#endif
