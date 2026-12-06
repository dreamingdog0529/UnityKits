using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    public static class SignalHostExtensions
    {
        public static Task<SignalCommandResult> InvokeAsync(this SignalHost host, string nodeId, CancellationToken cancellationToken = default)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Invoke(nodeId), cancellationToken);
        }

        public static Task<SignalCommandResult> SetValueAsync(this SignalHost host, string nodeId, SignalValue value, CancellationToken cancellationToken = default)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.SetValue(nodeId, value), cancellationToken);
        }

        public static Task<SignalCommandResult> CloseAsync(this SignalHost host, string nodeId, CancellationToken cancellationToken = default)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Close(nodeId), cancellationToken);
        }

        public static IDisposable RegisterButton(this SignalHost host, string id, Action onInvoke, string? label = null, Func<bool>? isEnabled = null, Action? onClose = null)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (onInvoke is null)
            {
                throw new ArgumentNullException(nameof(onInvoke));
            }

            return host.RegisterNode(new DelegateButtonNode(id, onInvoke, label, isEnabled, onClose));
        }

        public static IDisposable RegisterToggle(this SignalHost host, string id, Func<bool> getter, Action<bool> setter, string? label = null, Func<bool>? isEnabled = null)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return host.RegisterNode(new DelegateToggleNode(id, getter, setter, label, isEnabled));
        }

        public static IDisposable RegisterSlider(this SignalHost host, string id, SignalRange range, Func<double> getter, Action<double> setter, string? label = null, Func<bool>? isEnabled = null)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (range is null)
            {
                throw new ArgumentNullException(nameof(range));
            }

            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return host.RegisterNode(new DelegateSliderNode(id, range, getter, setter, label, isEnabled));
        }

        public static IDisposable RegisterSelect(this SignalHost host, string id, SignalOptions options, Func<string?> getter, Action<string> setter, string? label = null, Func<bool>? isEnabled = null)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (options is null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return host.RegisterNode(new DelegateSelectNode(id, options, getter, setter, label, isEnabled));
        }

        private sealed class DelegateButtonNode : SignalNodeBase
        {
            private readonly Action _onInvoke;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;
            private readonly Action? _onClose;
            private readonly string[] _actions;

            internal DelegateButtonNode(string id, Action onInvoke, string? label, Func<bool>? isEnabled, Action? onClose)
                : base(id)
            {
                _onInvoke = onInvoke;
                _label = label;
                _isEnabled = isEnabled;
                _onClose = onClose;
                _actions = onClose is null ? new[] { SignalActions.Invoke } : new[] { SignalActions.Close, SignalActions.Invoke };
            }

            public override SignalNodeSnapshot CaptureSnapshot() => new SignalNodeSnapshot(Id, SignalNodeKind.Button, _isEnabled?.Invoke() ?? true, _actions, label: _label);

            protected override SignalResult OnInvoke()
            {
                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                _onInvoke();
                return SignalResult.Succeeded();
            }

            protected override SignalResult OnClose()
            {
                if (_onClose is null)
                {
                    return base.OnClose();
                }

                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                _onClose();
                return SignalResult.Succeeded();
            }
        }

        private sealed class DelegateToggleNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };

            private readonly Func<bool> _getter;
            private readonly Action<bool> _setter;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;

            internal DelegateToggleNode(string id, Func<bool> getter, Action<bool> setter, string? label, Func<bool>? isEnabled)
                : base(id)
            {
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() => new SignalNodeSnapshot(Id, SignalNodeKind.Toggle, _isEnabled?.Invoke() ?? true, _actions, SignalValue.From(_getter()), _label);

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                if (!value.TryGetBoolean(out var boolean))
                {
                    return SignalResult.Rejected("InvalidValue", "Control '" + Id + "' requires a boolean value.");
                }

                _setter(boolean);
                return SignalResult.Succeeded();
            }
        }

        private sealed class DelegateSliderNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };

            private readonly SignalRange _range;
            private readonly Func<double> _getter;
            private readonly Action<double> _setter;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;

            internal DelegateSliderNode(string id, SignalRange range, Func<double> getter, Action<double> setter, string? label, Func<bool>? isEnabled)
                : base(id)
            {
                _range = range;
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() => new SignalNodeSnapshot(Id, SignalNodeKind.Slider, _isEnabled?.Invoke() ?? true, _actions, SignalValue.From(_getter()), _label, range: _range);

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                if (!_range.TryNormalize(value, out var normalized, out var error))
                {
                    return SignalResult.Rejected("InvalidValue", error);
                }

                _setter(normalized);
                return SignalResult.Succeeded();
            }
        }

        private sealed class DelegateSelectNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };

            private readonly SignalOptions _options;
            private readonly Func<string?> _getter;
            private readonly Action<string> _setter;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;

            internal DelegateSelectNode(string id, SignalOptions options, Func<string?> getter, Action<string> setter, string? label, Func<bool>? isEnabled)
                : base(id)
            {
                _options = options;
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() => new SignalNodeSnapshot(Id, SignalNodeKind.Select, _isEnabled?.Invoke() ?? true, _actions, SignalValue.From(_getter()), _label, options: _options);

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                if (!_options.TryValidate(value, out var option, out var error))
                {
                    return SignalResult.Rejected("InvalidValue", error);
                }

                _setter(option);
                return SignalResult.Succeeded();
            }
        }
    }
}
