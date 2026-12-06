#if UNITYKITS_UI_SIGNALROUTER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine.UIElements;
using UnityKits.SignalRouter;

namespace UnityKits.UI.SignalRouter
{
    public sealed class UiToolkitSignalBinder : IDisposable
    {
        private const double WholeNumberStep = 1.0;

        private static readonly Action<ILogger, string, string, Exception?> _logOperationRefused = LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1, nameof(UiToolkitSignalBinder)), "Control '{ControlId}' refused operation: {Reason}");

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

        public IDisposable BindRadioButtonGroup(string id, RadioButtonGroup target, IReadOnlyList<string> optionIds, string? label = null)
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

            return Register(new ToggleGroupNode(id, target, new SignalOptions(optionIds), optionsById, label, _logger));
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

            public override SignalNodeSnapshot CaptureSnapshot() => new(Id, SignalNodeKind.Button, _target.AcceptsInput(), _actions, label: _label);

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

            public override SignalNodeSnapshot CaptureSnapshot() => new(Id, SignalNodeKind.Toggle, _target.AcceptsInput(), _actions, SignalValue.From(_target.value), _label);

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!value.TryGetBoolean(out var requested))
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
                    var reason = "Control '" + Id + "' did not take the value: the selection group refused the change.";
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

            public override SignalNodeSnapshot CaptureSnapshot() => new(Id, SignalNodeKind.Slider, _target.AcceptsInput(), _actions, SignalValue.From((double)_target.value), _label, range: CreateRange());

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!CreateRange().TryNormalize(value, out var normalized, out var error))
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

            public override SignalNodeSnapshot CaptureSnapshot() => new(Id, SignalNodeKind.Slider, _target.AcceptsInput(), _actions, SignalValue.From((double)_target.value), _label, range: CreateRange());

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!_target.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                if (!CreateRange().TryNormalize(value, out var normalized, out var error))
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

            internal RadioButtonGroupNode(string id, RadioButtonGroup target, SignalOptions options, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _options = options;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var current = _target.value >= 0 && _target.value < _options.Items.Count ? SignalValue.From(_options.Items[_target.value]) : SignalValue.Null;
                return new(Id, SignalNodeKind.Select, _target.AcceptsInput(), _actions, current, _label, options: _options);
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

                for (var i = 0; i < _options.Items.Count; i++)
                {
                    if (string.Equals(_options.Items[i], optionId, StringComparison.Ordinal))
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
                SignalOptions? options = choices is not null && choices.Count > 0 ? new SignalOptions(choices) : null;
                var current = string.IsNullOrEmpty(_target.value) ? SignalValue.Null : SignalValue.From(_target.value);
                return new(Id, SignalNodeKind.Select, _target.AcceptsInput(), _actions, current, _label, options: options);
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

        private sealed class ToggleGroupNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };
            private readonly ToggleGroupController _target;
            private readonly SignalOptions _options;
            private readonly IReadOnlyDictionary<string, Toggle> _optionsById;
            private readonly string? _label;
            private readonly ILogger<UiToolkitSignalBinder> _logger;

            internal ToggleGroupNode(string id, ToggleGroupController target, SignalOptions options, IReadOnlyDictionary<string, Toggle> optionsById, string? label, ILogger<UiToolkitSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _options = options;
                _optionsById = optionsById;
                _label = label;
                _logger = logger;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var interactable = HasAnyInteractableMember();
                var value = SignalValue.Null;
                var selected = _target.SelectedToggle.CurrentValue;
                if (selected is not null)
                {
                    for (var i = 0; i < _options.Items.Count; i++)
                    {
                        var optionId = _options.Items[i];
                        if (_optionsById[optionId] == selected)
                        {
                            value = SignalValue.From(optionId);
                            break;
                        }
                    }
                }

                return new(Id, SignalNodeKind.Select, interactable, _actions, value, _label, options: _options);
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!value.TryGetString(out var optionId))
                {
                    var reason = "Control '" + Id + "' requires a string option id.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!_optionsById.TryGetValue(optionId, out var toggle))
                {
                    var reason = "Control '" + Id + "' has no option with id '" + optionId + "'.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!ContainsMember(_target.Members, toggle))
                {
                    var reason = "Control '" + Id + "' option '" + optionId + "' is not an active member of the group.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("InvalidValue", reason);
                }

                if (!toggle.AcceptsInput())
                {
                    var reason = "Control '" + Id + "' is not interactable.";
                    _logOperationRefused(_logger, Id, reason, null);
                    return SignalResult.Rejected("NotInteractable", reason);
                }

                _target.Select(toggle);
                return SignalResult.Succeeded();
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
