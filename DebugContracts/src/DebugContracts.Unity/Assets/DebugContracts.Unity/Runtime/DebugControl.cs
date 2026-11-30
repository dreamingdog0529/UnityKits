#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DebugContracts
{
    public enum DebugControlKind
    {
        Button,
        Slider,
        Toggle,
        Input,
        Select,
        Dialog,
        Custom,
    }

    [Flags]
    public enum DebugControlOperations
    {
        None = 0,

        Invoke = 1 << 0,

        SetValue = 1 << 1,

        Close = 1 << 2,
    }

    public sealed class DebugControlDescriptor
    {
        public DebugControlDescriptor(
            string id,
            DebugControlKind kind,
            DebugControlOperations operations,
            bool interactable,
            JsonElement? value = null,
            string? label = null,
            DebugControlSpec? spec = null,
            DebugControlValueFormat? valueFormat = null
        )
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            Id = id;
            Kind = kind;
            Operations = operations;
            Interactable = interactable;
            Value = value;
            Label = label;
            Spec = spec;
            ValueFormat = valueFormat;
        }

        public string Id { get; }

        public DebugControlKind Kind { get; }

        public DebugControlOperations Operations { get; }

        public bool Interactable { get; }

        public JsonElement? Value { get; }

        public string? Label { get; }

        public DebugControlSpec? Spec { get; }

        public DebugControlValueFormat? ValueFormat { get; }
    }

    /// <summary>
    /// 操作可能要素の種類固有情報の基底。スナップショットの JSON では、種類を表す
    /// "type" 判別子を持つ入れ子オブジェクトとして表れる。
    /// </summary>
    [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
    [JsonDerivedType(typeof(SliderSpec), "slider")]
    [JsonDerivedType(typeof(SelectSpec), "select")]
    public abstract class DebugControlSpec
    {
        protected DebugControlSpec() { }
    }

    public sealed class SliderSpec : DebugControlSpec
    {
        public SliderSpec(double min, double max, double? step = null)
        {
            DebugFiniteValue.Require(min, nameof(min));
            DebugFiniteValue.Require(max, nameof(max));
            if (min > max)
            {
                throw new ArgumentException("Min must not exceed max.", nameof(min));
            }

            if (step.HasValue)
            {
                DebugFiniteValue.Require(step.Value, nameof(step));
                if (step.Value <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(step),
                        step,
                        "Step must be positive."
                    );
                }
            }

            Min = min;
            Max = max;
            Step = step;
        }

        public double Min { get; }

        public double Max { get; }

        public double? Step { get; }
    }

    public sealed class SelectSpec : DebugControlSpec
    {
        public SelectSpec(IReadOnlyList<string> options)
        {
            if (options is null)
                throw new ArgumentNullException(nameof(options));

            // 呼び出し側のリストを保持すると、構築後の変更で検証の振る舞いが変わるためコピーする
            Options = new List<string>(options).AsReadOnly();
        }

        public IReadOnlyList<string> Options { get; }
    }

    public sealed class DebugControlValueFormat
    {
        public DebugControlValueFormat(
            IReadOnlyList<string> valueKinds,
            IReadOnlyList<JsonElement> examples,
            DebugControlSpec? constraints = null
        )
        {
            if (valueKinds is null)
                throw new ArgumentNullException(nameof(valueKinds));
            if (examples is null)
                throw new ArgumentNullException(nameof(examples));

            // SelectSpec と同じく、呼び出し側のリストの後からの変更を受けないようコピーする
            ValueKinds = new List<string>(valueKinds).AsReadOnly();
            Examples = new List<JsonElement>(examples).AsReadOnly();
            Constraints = constraints;
        }

        public IReadOnlyList<string> ValueKinds { get; }

        public DebugControlSpec? Constraints { get; }

        public IReadOnlyList<JsonElement> Examples { get; }
    }

    public sealed class DebugControlError
    {
        public DebugControlError(string code, string message)
        {
            if (code is null)
                throw new ArgumentNullException(nameof(code));
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            Code = code;
            Message = message;
        }

        public string Code { get; }

        public string Message { get; }
    }

    public static class DebugControlErrorCodes
    {
        public const string InvalidValue = "invalid_control_value";

        public const string OperationNotSupported = "operation_not_supported";

        public const string NotInteractable = "control_not_interactable";

        public const string OperationFailed = "operation_failed";
    }

    public readonly struct DebugControlResult
    {
        private DebugControlResult(DebugControlError? error)
        {
            Error = error;
        }

        public bool Success => Error is null;

        public DebugControlError? Error { get; }

        public static DebugControlResult Ok => new(null);

        public static DebugControlResult Fail(DebugControlError error)
        {
            if (error is null)
                throw new ArgumentNullException(nameof(error));

            return new DebugControlResult(error);
        }

        public static DebugControlResult Fail(string code, string message) =>
            new(new DebugControlError(code, message));
    }

    /// <summary>
    /// <see cref="DebugControlDescriptor.Value"/> として返す <see cref="JsonElement"/> は、
    /// 元の JsonDocument の寿命に縛られない形（Clone 済み、または SerializeToElement で
    /// 生成したもの）にすること。呼び出しはゲームのメインスレッドで行われる前提で、
    /// スレッドセーフ化はしない。
    /// </summary>
    public interface IDebugControl
    {
        string Id { get; }

        DebugControlDescriptor Describe();

        DebugControlResult TryInvoke();

        DebugControlResult TrySetValue(JsonElement value);

        DebugControlResult TryClose();
    }

    /// <summary>
    /// 値の意味論は種類別の基底（<see cref="ButtonControlBase"/> 等）とその派生が持ち、
    /// この共通基底は持たない。
    /// </summary>
    public abstract class DebugControlBase : IDebugControl
    {
        protected DebugControlBase(string id)
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));

            Id = id;
        }

        public string Id { get; }

        public virtual DebugControlDescriptor Describe() =>
            new(Id, Kind, Operations, Interactable, CaptureValue(), Label, Spec, ValueFormat);

        protected virtual DebugControlKind Kind => DebugControlKind.Custom;

        protected virtual DebugControlOperations Operations => DebugControlOperations.None;

        protected virtual bool Interactable => true;

        protected DebugControlResult NotInteractableResult() =>
            DebugControlResult.Fail(
                DebugControlErrorCodes.NotInteractable,
                $"Control '{Id}' is not interactable."
            );

        protected virtual string? Label => null;

        protected virtual DebugControlSpec? Spec => null;

        protected virtual DebugControlValueFormat? ValueFormat => null;

        protected virtual JsonElement? CaptureValue() => null;

        public virtual DebugControlResult TryInvoke() =>
            DebugControlResult.Fail(
                DebugControlErrorCodes.OperationNotSupported,
                $"Control '{Id}' does not support invoke."
            );

        public virtual DebugControlResult TrySetValue(JsonElement value) =>
            DebugControlResult.Fail(
                DebugControlErrorCodes.OperationNotSupported,
                $"Control '{Id}' does not support setValue."
            );

        public virtual DebugControlResult TryClose() =>
            DebugControlResult.Fail(
                DebugControlErrorCodes.OperationNotSupported,
                $"Control '{Id}' does not support close."
            );
    }

    public abstract class ButtonControlBase : DebugControlBase
    {
        protected ButtonControlBase(string id)
            : base(id) { }

        protected override DebugControlKind Kind => DebugControlKind.Button;

        protected override DebugControlOperations Operations => DebugControlOperations.Invoke;

        public sealed override DebugControlResult TryInvoke()
        {
            if (!Interactable)
                return NotInteractableResult();

            return OnInvoke();
        }

        protected abstract DebugControlResult OnInvoke();
    }

    public abstract class DialogControlBase : DebugControlBase
    {
        protected DialogControlBase(string id)
            : base(id) { }

        protected override DebugControlKind Kind => DebugControlKind.Dialog;

        protected override DebugControlOperations Operations => DebugControlOperations.Close;

        public sealed override DebugControlResult TryClose()
        {
            if (!Interactable)
                return NotInteractableResult();

            return OnClose();
        }

        protected abstract DebugControlResult OnClose();
    }

    public abstract class SliderControlBase : DebugControlBase
    {
        protected SliderControlBase(string id, SliderSpec spec, double initialValue)
            : base(id)
        {
            SliderSpec = spec ?? throw new ArgumentNullException(nameof(spec));

            DebugFiniteValue.Require(initialValue, nameof(initialValue));
            if (initialValue < spec.Min || initialValue > spec.Max)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(initialValue),
                    initialValue,
                    "Initial value must be within the slider range."
                );
            }

            Value = initialValue;
            ValueFormat = new DebugControlValueFormat(
                new[] { "number" },
                new[] { DebugControlValue.Of(spec.Min), DebugControlValue.Of(spec.Max) },
                spec
            );
        }

        public SliderSpec SliderSpec { get; }

        public double Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Slider;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlSpec? Spec => SliderSpec;

        protected override DebugControlValueFormat ValueFormat { get; }

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            var result = TryNormalizeValue(value, SliderSpec, out var normalized);
            if (!result.Success)
            {
                return result;
            }

            Value = normalized;
            OnValueApplied(normalized);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(double value) { }

        protected static DebugControlResult TryNormalizeValue(
            JsonElement value,
            SliderSpec spec,
            out double result
        )
        {
            result = 0;

            if (spec is null)
                throw new ArgumentNullException(nameof(spec));

            if (
                value.ValueKind != JsonValueKind.Number
                || !value.TryGetDouble(out var number)
                || double.IsNaN(number)
                || double.IsInfinity(number)
            )
            {
                return DebugControlResult.Fail(
                    DebugControlErrorCodes.InvalidValue,
                    "Value must be a finite number."
                );
            }

            if (number < spec.Min || number > spec.Max)
            {
                return DebugControlResult.Fail(
                    DebugControlErrorCodes.InvalidValue,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Value must be between {0} and {1}: {2}",
                        spec.Min,
                        spec.Max,
                        number
                    )
                );
            }

            if (spec.Step is > 0)
            {
                var steps = Math.Round(
                    (number - spec.Min) / spec.Step.Value,
                    MidpointRounding.AwayFromZero
                );
                number = spec.Min + steps * spec.Step.Value;
                if (number > spec.Max)
                    number = spec.Max;
            }

            result = number;
            return DebugControlResult.Ok;
        }
    }

    public abstract class ToggleControlBase : DebugControlBase
    {
        private static readonly DebugControlValueFormat _format = new(
            new[] { "boolean" },
            new[] { DebugControlValue.Of(true), DebugControlValue.Of(false) }
        );

        protected ToggleControlBase(string id, bool initialValue = false)
            : base(id)
        {
            Value = initialValue;
        }

        public bool Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Toggle;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlValueFormat? ValueFormat => _format;

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return DebugControlResult.Fail(
                    DebugControlErrorCodes.InvalidValue,
                    "Value must be true or false."
                );
            }

            Value = value.GetBoolean();
            OnValueApplied(Value);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(bool value) { }
    }

    public abstract class SelectControlBase : DebugControlBase
    {
        protected SelectControlBase(string id, SelectSpec spec, string initialValue)
            : base(id)
        {
            SelectSpec = spec ?? throw new ArgumentNullException(nameof(spec));

            if (!Contains(spec.Options, initialValue))
            {
                throw new ArgumentException(
                    $"Initial value is not one of the options: {initialValue}",
                    nameof(initialValue)
                );
            }

            Value = initialValue;

            var examples = new List<JsonElement>();
            foreach (var option in spec.Options)
            {
                if (examples.Count >= 2)
                    break;
                examples.Add(DebugControlValue.Of(option));
            }

            ValueFormat = new DebugControlValueFormat(new[] { "string" }, examples, spec);
        }

        public SelectSpec SelectSpec { get; }

        public string Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Select;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlSpec? Spec => SelectSpec;

        protected override DebugControlValueFormat ValueFormat { get; }

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            if (value.ValueKind != JsonValueKind.String)
            {
                return DebugControlResult.Fail(
                    DebugControlErrorCodes.InvalidValue,
                    "Value must be a string."
                );
            }

            var selected = value.GetString()!;
            if (!Contains(SelectSpec.Options, selected))
            {
                return DebugControlResult.Fail(
                    DebugControlErrorCodes.InvalidValue,
                    $"Value must be one of the options: {selected}"
                );
            }

            Value = selected;
            OnValueApplied(selected);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(string value) { }

        private static bool Contains(IReadOnlyList<string> options, string value)
        {
            foreach (var option in options)
            {
                if (string.Equals(option, value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public abstract class InputControlBase : DebugControlBase
    {
        private static readonly DebugControlValueFormat _format = new(
            new[] { "string", "number", "boolean" },
            new[] { DebugControlValue.Of("text") }
        );

        protected InputControlBase(string id, string initialValue = "")
            : base(id)
        {
            Value = initialValue;
        }

        public string Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Input;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlValueFormat? ValueFormat => _format;

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            string text;
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    text = value.GetString()!;
                    break;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    text = value.GetRawText();
                    break;
                default:
                    return DebugControlResult.Fail(
                        DebugControlErrorCodes.InvalidValue,
                        "Value must be a string."
                    );
            }

            Value = text;
            OnValueApplied(text);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(string value) { }
    }

    public interface IDebugControlRegistry
    {
        IDisposable Register(IDebugControl control);

        bool TryGet(string id, [NotNullWhen(true)] out IDebugControl? control);

        IReadOnlyList<IDebugControl> Controls { get; }
    }

    public sealed class DebugControlRegistry : IDebugControlRegistry
    {
        private readonly Dictionary<string, IDebugControl> _controls = new(StringComparer.Ordinal);

        public IDisposable Register(IDebugControl control)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            if (_controls.ContainsKey(control.Id))
            {
                throw new InvalidOperationException(
                    $"A debug control is already registered: {control.Id}"
                );
            }

            _controls.Add(control.Id, control);
            return new Registration(this, control);
        }

        public bool TryGet(string id, [NotNullWhen(true)] out IDebugControl? control)
        {
            return _controls.TryGetValue(id, out control);
        }

        public IReadOnlyList<IDebugControl> Controls
        {
            get
            {
                var list = new List<IDebugControl>(_controls.Values);
                list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                return list;
            }
        }

        private void Unregister(IDebugControl control)
        {
            // 解除後に同じ ID が別要素で再登録されていた場合は、そちらを消さない
            if (
                _controls.TryGetValue(control.Id, out var current)
                && ReferenceEquals(current, control)
            )
            {
                _controls.Remove(control.Id);
            }
        }

        private sealed class Registration : IDisposable
        {
            private DebugControlRegistry? _registry;
            private readonly IDebugControl _control;

            public Registration(DebugControlRegistry registry, IDebugControl control)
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

    /// <summary>
    /// System.Text.Json の既定設定は NaN と無限大を書けず例外になるため、
    /// JSON へ公開する数値は構築時点で有限であることを検証する
    /// </summary>
    internal static class DebugFiniteValue
    {
        public static void Require(double value, string paramName)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(paramName, value, "Value must be finite.");
            }
        }

        public static void Require(double? value, string paramName)
        {
            if (value.HasValue)
            {
                Require(value.Value, paramName);
            }
        }
    }

    public static class DebugControlValue
    {
        public static JsonElement Of<T>(T value) => JsonSerializer.SerializeToElement(value);
    }
}
