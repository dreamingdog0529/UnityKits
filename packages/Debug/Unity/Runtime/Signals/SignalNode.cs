using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    public static class SignalNode
    {
        private static readonly string[] _invokeActions = { SignalActions.Invoke };
        private static readonly string[] _setValueActions = { SignalActions.SetValue };
        private static readonly string[] _closeActions = { SignalActions.Close };

        public static ISignalNode Button(
            string id,
            Action onInvoke,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (onInvoke is null)
            {
                throw new ArgumentNullException(nameof(onInvoke));
            }

            return new ButtonSignalNode(id, onInvoke, label, isEnabled, parentId);
        }

        public static ISignalNode Toggle(
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return new ToggleSignalNode(id, getter, setter, label, isEnabled, parentId);
        }

        public static ISignalNode Slider(
            string id,
            double min,
            double max,
            Func<double> getter,
            Action<double> setter,
            double? step = null,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => Slider(id, new SignalRange(min, max, step), getter, setter, label, isEnabled, parentId);

        public static ISignalNode Slider(
            string id,
            SignalRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return new SliderSignalNode(id, range, getter, setter, label, isEnabled, parentId);
        }

        public static ISignalNode Select(
            string id,
            IReadOnlyList<string> options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        ) => Select(id, new SignalOptions(options), getter, setter, label, isEnabled, parentId);

        public static ISignalNode Select(
            string id,
            SignalOptions options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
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

            return new SelectSignalNode(id, options, getter, setter, label, isEnabled, parentId);
        }

        public static ISignalNode Input(
            string id,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return new InputSignalNode(id, getter, setter, label, isEnabled, parentId);
        }

        public static ISignalNode Dialog(
            string id,
            Action onClose,
            string? label = null,
            Func<bool>? isEnabled = null,
            string? parentId = null
        )
        {
            if (onClose is null)
            {
                throw new ArgumentNullException(nameof(onClose));
            }

            return new DialogSignalNode(id, onClose, label, isEnabled, parentId);
        }

        internal static SignalNodeSnapshot CaptureSafe(ISignalNode node)
        {
            try
            {
                return node.CaptureSnapshot();
            }
            catch (Exception ex)
            {
                return new SignalNodeSnapshot(
                    node.Id,
                    SignalNodeKind.Custom,
                    isEnabled: false,
                    Array.Empty<string>(),
                    error: ex.Message
                );
            }
        }

        private abstract class DelegateNodeBase : SignalNodeBase
        {
            private readonly Func<bool>? _isEnabled;

            protected DelegateNodeBase(string id, string? label, Func<bool>? isEnabled, string? parentId)
                : base(id)
            {
                Label = string.IsNullOrWhiteSpace(label) ? id : label;
                _isEnabled = isEnabled;
                ParentId = parentId;
            }

            protected string Label { get; }

            protected string? ParentId { get; }

            protected bool EvaluateEnabled(out SignalResult failure)
            {
                try
                {
                    if (_isEnabled is null || _isEnabled())
                    {
                        failure = default;
                        return true;
                    }

                    failure = SignalResult.Rejected("NodeDisabled", $"Node '{Id}' is currently disabled.");
                    return false;
                }
                catch (Exception ex)
                {
                    failure = SignalResult.Failed("OperationFailed", ex.Message);
                    return false;
                }
            }

            protected bool TryReadEnabled(out string? error)
            {
                error = null;
                if (_isEnabled is null)
                {
                    return true;
                }

                try
                {
                    return _isEnabled();
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                    return false;
                }
            }
        }

        private sealed class ButtonSignalNode : DelegateNodeBase
        {
            private readonly Action _onInvoke;

            public ButtonSignalNode(string id, Action onInvoke, string? label, Func<bool>? isEnabled, string? parentId)
                : base(id, label, isEnabled, parentId)
            {
                _onInvoke = onInvoke;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Button,
                    enabled,
                    _invokeActions,
                    label: Label,
                    parentId: ParentId,
                    error: error
                );
            }

            protected override SignalResult OnInvoke()
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                try
                {
                    _onInvoke();
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }

        private sealed class ToggleSignalNode : DelegateNodeBase
        {
            private readonly Func<bool> _getter;
            private readonly Action<bool> _setter;

            public ToggleSignalNode(
                string id,
                Func<bool> getter,
                Action<bool> setter,
                string? label,
                Func<bool>? isEnabled,
                string? parentId
            )
                : base(id, label, isEnabled, parentId)
            {
                _getter = getter;
                _setter = setter;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                var value = SignalValue.None;
                try
                {
                    value = SignalValue.FromBool(_getter());
                }
                catch (Exception ex)
                {
                    error ??= ex.Message;
                }

                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Toggle,
                    enabled,
                    _setValueActions,
                    value: value,
                    label: Label,
                    parentId: ParentId,
                    error: error
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                if (!value.TryGetBool(out var boolValue))
                {
                    return SignalResult.Rejected("InvalidValue", $"Node '{Id}' requires a boolean value.");
                }

                try
                {
                    _setter(boolValue);
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }

        private sealed class SliderSignalNode : DelegateNodeBase
        {
            private readonly SignalRange _range;
            private readonly Func<double> _getter;
            private readonly Action<double> _setter;

            public SliderSignalNode(
                string id,
                SignalRange range,
                Func<double> getter,
                Action<double> setter,
                string? label,
                Func<bool>? isEnabled,
                string? parentId
            )
                : base(id, label, isEnabled, parentId)
            {
                _range = range;
                _getter = getter;
                _setter = setter;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                var value = SignalValue.None;
                try
                {
                    value = SignalValue.FromNumber(_getter());
                }
                catch (Exception ex)
                {
                    error ??= ex.Message;
                }

                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Slider,
                    enabled,
                    _setValueActions,
                    value: value,
                    label: Label,
                    parentId: ParentId,
                    range: _range,
                    error: error
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                if (!value.TryGetNumber(out var numberValue))
                {
                    return SignalResult.Rejected("InvalidValue", $"Node '{Id}' requires a numeric value.");
                }

                if (!_range.Contains(numberValue))
                {
                    return SignalResult.Rejected(
                        "OutOfRange",
                        $"Value {numberValue} is outside range {_range} for node '{Id}'."
                    );
                }

                try
                {
                    _setter(numberValue);
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }

        private sealed class SelectSignalNode : DelegateNodeBase
        {
            private readonly SignalOptions _options;
            private readonly Func<string> _getter;
            private readonly Action<string> _setter;

            public SelectSignalNode(
                string id,
                SignalOptions options,
                Func<string> getter,
                Action<string> setter,
                string? label,
                Func<bool>? isEnabled,
                string? parentId
            )
                : base(id, label, isEnabled, parentId)
            {
                _options = options;
                _getter = getter;
                _setter = setter;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                var value = SignalValue.None;
                try
                {
                    value = SignalValue.FromString(_getter());
                }
                catch (Exception ex)
                {
                    error ??= ex.Message;
                }

                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Select,
                    enabled,
                    _setValueActions,
                    value: value,
                    label: Label,
                    parentId: ParentId,
                    options: _options,
                    error: error
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                if (!value.TryGetString(out var optionValue))
                {
                    return SignalResult.Rejected("InvalidValue", $"Node '{Id}' requires a string option value.");
                }

                if (!_options.Contains(optionValue))
                {
                    return SignalResult.Rejected(
                        "InvalidOption",
                        $"Value '{optionValue}' is not a valid option for node '{Id}'."
                    );
                }

                try
                {
                    _setter(optionValue);
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }

        private sealed class InputSignalNode : DelegateNodeBase
        {
            private readonly Func<string> _getter;
            private readonly Action<string> _setter;

            public InputSignalNode(
                string id,
                Func<string> getter,
                Action<string> setter,
                string? label,
                Func<bool>? isEnabled,
                string? parentId
            )
                : base(id, label, isEnabled, parentId)
            {
                _getter = getter;
                _setter = setter;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                var value = SignalValue.None;
                try
                {
                    value = SignalValue.FromString(_getter() ?? string.Empty);
                }
                catch (Exception ex)
                {
                    error ??= ex.Message;
                }

                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Input,
                    enabled,
                    _setValueActions,
                    value: value,
                    label: Label,
                    parentId: ParentId,
                    error: error
                );
            }

            protected override SignalResult OnSetValue(SignalValue value)
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                if (!value.TryGetString(out var textValue))
                {
                    return SignalResult.Rejected("InvalidValue", $"Node '{Id}' requires a string value.");
                }

                try
                {
                    _setter(textValue);
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }

        private sealed class DialogSignalNode : DelegateNodeBase
        {
            private readonly Action _onClose;

            public DialogSignalNode(string id, Action onClose, string? label, Func<bool>? isEnabled, string? parentId)
                : base(id, label, isEnabled, parentId)
            {
                _onClose = onClose;
            }

            public override SignalNodeSnapshot CaptureSnapshot()
            {
                var enabled = TryReadEnabled(out var error);
                return new SignalNodeSnapshot(
                    Id,
                    SignalNodeKind.Dialog,
                    enabled,
                    _closeActions,
                    label: Label,
                    parentId: ParentId,
                    error: error
                );
            }

            protected override SignalResult OnClose()
            {
                if (!EvaluateEnabled(out var failure))
                {
                    return failure;
                }

                try
                {
                    _onClose();
                    return SignalResult.Succeeded();
                }
                catch (Exception ex)
                {
                    return SignalResult.Failed("OperationFailed", ex.Message);
                }
            }
        }
    }
}
