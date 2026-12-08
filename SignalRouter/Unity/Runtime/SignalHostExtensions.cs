using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Tracks a group of node and state provider registrations and unregisters them together on <see cref="Dispose"/>.
    /// </summary>
    public sealed class SignalNodeScope : IDisposable
    {
        private readonly SignalHost _host;
        private readonly List<IDisposable> _registrations = new List<IDisposable>();
        private bool _disposed;

        internal SignalNodeScope(SignalHost host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>Gets the number of registrations currently held by this scope.</summary>
        public int Count => _registrations.Count;

        /// <summary>Registers a custom <see cref="ISignalNode"/> within this scope.</summary>
        public SignalNodeScope Node(ISignalNode node)
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterNode(node));
            return this;
        }

        /// <summary>Registers a delegate-backed button node within this scope.</summary>
        public SignalNodeScope Button(
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isEnabled = null,
            Action? onClose = null
        )
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterButton(id, onInvoke, label, isEnabled, onClose));
            return this;
        }

        /// <summary>Registers a delegate-backed toggle node within this scope.</summary>
        public SignalNodeScope Toggle(
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterToggle(id, getter, setter, label, isEnabled));
            return this;
        }

        /// <summary>Registers a delegate-backed slider node within this scope.</summary>
        public SignalNodeScope Slider(
            string id,
            SignalRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterSlider(id, range, getter, setter, label, isEnabled));
            return this;
        }

        /// <summary>Registers a delegate-backed input node within this scope.</summary>
        public SignalNodeScope Input(
            string id,
            Func<string?> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            Func<string, string?>? validator = null
        )
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterInput(id, getter, setter, label, isEnabled, validator));
            return this;
        }

        /// <summary>Registers a delegate-backed select node within this scope.</summary>
        public SignalNodeScope Select(
            string id,
            SignalOptions options,
            Func<string?> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterSelect(id, options, getter, setter, label, isEnabled));
            return this;
        }

        /// <summary>Registers a named state provider within this scope.</summary>
        public SignalNodeScope StateProvider(string name, Func<IReadOnlyDictionary<string, SignalValue>> provider)
        {
            ThrowIfDisposed();
            _registrations.Add(_host.RegisterStateProvider(name, provider));
            return this;
        }

        /// <summary>Disposes all registrations owned by this scope in reverse registration order.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            List<Exception>? exceptions = null;
            for (var i = _registrations.Count - 1; i >= 0; i--)
            {
                try
                {
                    _registrations[i].Dispose();
                }
                catch (Exception exception)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(exception);
                }
            }

            _registrations.Clear();

            if (exceptions is not null)
            {
                if (exceptions.Count == 1)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
                }

                throw new AggregateException(exceptions);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalNodeScope));
            }
        }
    }

    /// <summary>
    /// Convenience extension methods for registering delegate-backed nodes and dispatching standard commands on <see cref="SignalHost"/>.
    /// </summary>
    public static class SignalHostExtensions
    {
        /// <summary>Begins a <see cref="SignalNodeScope"/> for registering multiple nodes and state providers together.</summary>
        public static SignalNodeScope BeginScope(this SignalHost host)
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return new SignalNodeScope(host);
        }

        /// <summary>Sends a standard <see cref="SignalActions.Invoke"/> command to the specified node.</summary>
        public static Task<SignalCommandResult> InvokeAsync(
            this SignalHost host,
            string nodeId,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Invoke(nodeId), cancellationToken);
        }

        /// <summary>Sends a standard <see cref="SignalActions.SetValue"/> command to the specified node.</summary>
        public static Task<SignalCommandResult> SetValueAsync(
            this SignalHost host,
            string nodeId,
            SignalValue value,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.SetValue(nodeId, value), cancellationToken);
        }

        /// <summary>Sends a standard <see cref="SignalActions.Close"/> command to the specified node.</summary>
        public static Task<SignalCommandResult> CloseAsync(
            this SignalHost host,
            string nodeId,
            CancellationToken cancellationToken = default
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            return host.SendAsync(SignalCommand.Close(nodeId), cancellationToken);
        }

        /// <summary>Registers a delegate-backed button node with the host.</summary>
        public static IDisposable RegisterButton(
            this SignalHost host,
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isEnabled = null,
            Action? onClose = null
        )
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

        /// <summary>Registers a delegate-backed toggle node with the host.</summary>
        public static IDisposable RegisterToggle(
            this SignalHost host,
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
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

        /// <summary>Registers a delegate-backed slider node with the host.</summary>
        public static IDisposable RegisterSlider(
            this SignalHost host,
            string id,
            SignalRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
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

        /// <summary>Registers a delegate-backed text input node with the host.</summary>
        public static IDisposable RegisterInput(
            this SignalHost host,
            string id,
            Func<string?> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            Func<string, string?>? validator = null
        )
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

            return host.RegisterNode(new DelegateInputNode(id, getter, setter, label, isEnabled, validator));
        }

        /// <summary>Registers a delegate-backed select node with the host.</summary>
        public static IDisposable RegisterSelect(
            this SignalHost host,
            string id,
            SignalOptions options,
            Func<string?> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null
        )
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
            private static readonly string[] _invokeOnlyActions = { SignalActions.Invoke };
            private static readonly string[] _closeAndInvokeActions = { SignalActions.Close, SignalActions.Invoke };

            private readonly Action _onInvoke;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;
            private readonly Action? _onClose;
            private readonly string[] _actions;

            internal DelegateButtonNode(
                string id,
                Action onInvoke,
                string? label,
                Func<bool>? isEnabled,
                Action? onClose
            )
                : base(id)
            {
                _onInvoke = onInvoke;
                _label = label;
                _isEnabled = isEnabled;
                _onClose = onClose;
                _actions = onClose is null ? _invokeOnlyActions : _closeAndInvokeActions;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Button,
                    _isEnabled?.Invoke() ?? true,
                    _actions,
                    label: _label
                );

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

            internal DelegateToggleNode(
                string id,
                Func<bool> getter,
                Action<bool> setter,
                string? label,
                Func<bool>? isEnabled
            )
                : base(id)
            {
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Toggle,
                    _isEnabled?.Invoke() ?? true,
                    _actions,
                    SignalValue.From(_getter()),
                    _label
                );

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

            internal DelegateSliderNode(
                string id,
                SignalRange range,
                Func<double> getter,
                Action<double> setter,
                string? label,
                Func<bool>? isEnabled
            )
                : base(id)
            {
                _range = range;
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Slider,
                    _isEnabled?.Invoke() ?? true,
                    _actions,
                    SignalValue.From(_getter()),
                    _label,
                    range: _range
                );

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

        private sealed class DelegateInputNode : SignalNodeBase
        {
            private static readonly string[] _actions = { SignalActions.SetValue };

            private readonly Func<string?> _getter;
            private readonly Action<string> _setter;
            private readonly string? _label;
            private readonly Func<bool>? _isEnabled;
            private readonly Func<string, string?>? _validator;

            internal DelegateInputNode(
                string id,
                Func<string?> getter,
                Action<string> setter,
                string? label,
                Func<bool>? isEnabled,
                Func<string, string?>? validator
            )
                : base(id)
            {
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
                _validator = validator;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Input,
                    _isEnabled?.Invoke() ?? true,
                    _actions,
                    SignalValue.From(_getter()),
                    _label
                );

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!(_isEnabled?.Invoke() ?? true))
                {
                    return SignalResult.Rejected("NotInteractable", "Control '" + Id + "' is not interactable.");
                }

                if (!value.TryGetString(out var text))
                {
                    return SignalResult.Rejected("InvalidValue", "Control '" + Id + "' requires a string value.");
                }

                if (_validator is not null)
                {
                    var error = _validator(text);
                    if (!string.IsNullOrEmpty(error))
                    {
                        return SignalResult.Rejected("InvalidValue", error);
                    }
                }

                _setter(text);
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

            internal DelegateSelectNode(
                string id,
                SignalOptions options,
                Func<string?> getter,
                Action<string> setter,
                string? label,
                Func<bool>? isEnabled
            )
                : base(id)
            {
                _options = options;
                _getter = getter;
                _setter = setter;
                _label = label;
                _isEnabled = isEnabled;
            }

            public override SignalNodeSnapshot CaptureSnapshot() =>
                new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Select,
                    _isEnabled?.Invoke() ?? true,
                    _actions,
                    SignalValue.From(_getter()),
                    _label,
                    options: _options
                );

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
