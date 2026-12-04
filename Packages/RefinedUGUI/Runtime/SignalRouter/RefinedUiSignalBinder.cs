#if REFINEDUGUI_SUPPORT_SIGNALROUTER
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using R3;
using UnityKits.SignalRouter.Adapter.Unity;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.RefinedUGUI.SignalRouter
{
    public sealed class RefinedUiSignalBinder : IDisposable
    {
        private const double WholeNumberStep = 1.0;

        private static readonly Action<ILogger, string, string, Exception?> _logOperationRefused = LoggerMessage.Define<string, string>(LogLevel.Warning, new EventId(1, nameof(RefinedUiSignalBinder)), "Control '{ControlId}' refused operation: {Reason}");

        private readonly ControlCatalog _catalog;

        private readonly ILogger<RefinedUiSignalBinder> _logger;

        private readonly List<Binding> _bindings = new();

        private bool _disposed;

        public RefinedUiSignalBinder(ControlCatalog catalog, ILogger<RefinedUiSignalBinder>? logger = null)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _logger = logger ?? NullLogger<RefinedUiSignalBinder>.Instance;
        }

        public IDisposable BindButton(string id, RefinedButton target, string? label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));

            var control = new ButtonControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            var stateSubscription = target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlocked.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggle(string id, RefinedToggle target, string? label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));

            var control = new ToggleControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            var isOnSubscription = target.IsOn.Skip(1).Subscribe(_ => binding.Refresh());
            var stateSubscription = target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlocked.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                isOnSubscription.Dispose();
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindSlider(string id, RefinedSlider target, string? label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));

            var control = new SliderControl(id, target, label, _logger);
            var binding = new Binding(this, control);
            var valueSubscription = target.Value.Skip(1).Subscribe(_ => binding.Refresh());
            var stateSubscription = target.IsInteractableInHierarchy.Skip(1).Subscribe(_ => binding.Refresh());
            var blockedSubscription = target.IsInputBlocked.Skip(1).Subscribe(_ => binding.Refresh());
            binding.Track(_catalog.Register(control), () =>
            {
                valueSubscription.Dispose();
                stateSubscription.Dispose();
                blockedSubscription.Dispose();
            });
            _bindings.Add(binding);
            return binding;
        }

        public IDisposable BindToggleGroup(string id, RefinedToggleGroup target, IReadOnlyDictionary<string, RefinedToggle> options, string? label = null)
        {
            ThrowIfDisposed();
            if (target == null)
                throw new ArgumentNullException(nameof(target));
            if (options == null)
                throw new ArgumentNullException(nameof(options));
            if (options.Count == 0)
                throw new ArgumentException("A toggle group binding requires at least one option.", nameof(options));

            var optionIds = new List<string>(options.Count);
            var optionsById = new Dictionary<string, RefinedToggle>(options.Count, StringComparer.Ordinal);
            foreach (var pair in options)
            {
                if (string.IsNullOrEmpty(pair.Key))
                    throw new ArgumentException("Option ids must be non-empty.", nameof(options));
                if (pair.Value == null)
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

        private void Release(Binding binding)
        {
            _bindings.Remove(binding);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(RefinedUiSignalBinder));
        }

        private sealed class Binding : IDisposable
        {
            private readonly RefinedUiSignalBinder _owner;

            private readonly List<Action> _unsubscribers = new();

            private IDisposable? _registration;

            private bool _disposed;

            internal Binding(RefinedUiSignalBinder owner, IControl control)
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
                {
                    _owner._catalog.Refresh(Control);
                }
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
            private readonly RefinedButton _target;

            private readonly string? _label;

            private readonly ILogger<RefinedUiSignalBinder> _logger;

            internal ButtonControl(string id, RefinedButton target, string? label, ILogger<RefinedUiSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target != null && _target.AcceptsInput;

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

                _target.PerformClick();
                error = string.Empty;
                return true;
            }
        }

        private sealed class ToggleControl : ControlBase
        {
            private readonly RefinedToggle _target;

            private readonly string? _label;

            private readonly ILogger<RefinedUiSignalBinder> _logger;

            internal ToggleControl(string id, RefinedToggle target, string? label, ILogger<RefinedUiSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target != null && _target.AcceptsInput;

            public override ControlDescriptor Describe()
            {
                var value = _target != null && _target.IsOn.CurrentValue;
                return new ControlDescriptor(Id, ControlKind.Toggle, ControlOperations.SetValue, AcceptsInput, FieldValue.Of(value), _label);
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
                _target.SetIsOn(requested);
                if (_target.IsOn.CurrentValue != requested)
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
            private readonly RefinedSlider _target;

            private readonly string? _label;

            private readonly ILogger<RefinedUiSignalBinder> _logger;

            internal SliderControl(string id, RefinedSlider target, string? label, ILogger<RefinedUiSignalBinder> logger)
                : base(id)
            {
                _target = target;
                _label = label;
                _logger = logger;
            }

            private bool AcceptsInput => _target != null && _target.AcceptsInput;

            public override ControlDescriptor Describe()
            {
                var currentValue = _target != null ? (double)_target.Value.CurrentValue : 0.0;
                return new ControlDescriptor(Id, ControlKind.Slider, ControlOperations.SetValue, AcceptsInput, FieldValue.Of(currentValue), _label, CreateSpec());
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
                _target.SetValue(requested);
                if (_target.Value.CurrentValue != requested)
                {
                    error = "Control '" + Id + "' did not take the value.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                error = string.Empty;
                return true;
            }

            private SliderSpec CreateSpec()
            {
                if (_target == null)
                    return new SliderSpec(0.0, 0.0);

                return new SliderSpec(_target.MinValue, _target.MaxValue, _target.WholeNumbers ? WholeNumberStep : null);
            }
        }

        private sealed class ToggleGroupControl : ControlBase
        {
            private readonly RefinedToggleGroup _target;

            private readonly IReadOnlyList<string> _optionIds;

            private readonly IReadOnlyDictionary<string, RefinedToggle> _optionsById;

            private readonly string? _label;

            private readonly ILogger<RefinedUiSignalBinder> _logger;

            internal ToggleGroupControl(string id, RefinedToggleGroup target, IReadOnlyList<string> optionIds, IReadOnlyDictionary<string, RefinedToggle> optionsById, string? label, ILogger<RefinedUiSignalBinder> logger)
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
                var interactable = _target != null && _target.isActiveAndEnabled;
                FieldValue? value = null;

                if (_target != null)
                {
                    var selected = _target.SelectedToggle.CurrentValue;
                    if (selected != null)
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

                if (_target == null || !_target.isActiveAndEnabled)
                {
                    error = "Control '" + Id + "' is not interactable.";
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

                if (toggle == null || !ContainsMember(_target.Members, toggle))
                {
                    error = "Control '" + Id + "' option '" + optionId + "' is not an active member of the group.";
                    _logOperationRefused(_logger, Id, error, null);
                    return false;
                }

                _target.Select(toggle);
                error = string.Empty;
                return true;
            }

            private static bool ContainsMember(IReadOnlyList<RefinedToggle> members, RefinedToggle target)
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
