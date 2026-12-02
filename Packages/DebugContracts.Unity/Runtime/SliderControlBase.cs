using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace UnityKits.DebugContracts
{
    public abstract class SliderControlBase : DebugControlBase
    {
        private static readonly IReadOnlyList<string> NumberValueKinds = new[] { "number" };

        protected SliderControlBase(string id, SliderSpec spec, double initialValue)
            : base(id)
        {
            SliderSpec = spec ?? throw new ArgumentNullException(nameof(spec));

            DebugFiniteValue.Require(initialValue, nameof(initialValue));
            if (initialValue < spec.Min || initialValue > spec.Max)
            {
                throw new ArgumentOutOfRangeException(nameof(initialValue), initialValue, "Initial value must be within the slider range.");
            }

            Value = initialValue;
            Examples = new[] { DebugControlValue.Of(spec.Min), DebugControlValue.Of(spec.Max) };
        }

        public SliderSpec SliderSpec { get; }

        public double Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Slider;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlSpec? Spec => SliderSpec;

        protected override IReadOnlyList<string> ValueKinds => NumberValueKinds;

        protected override IReadOnlyList<JsonElement> Examples { get; }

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

        protected static DebugControlResult TryNormalizeValue(JsonElement value, SliderSpec spec, out double result)
        {
            result = 0;

            if (spec is null)
                throw new ArgumentNullException(nameof(spec));

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || double.IsNaN(number) || double.IsInfinity(number))
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, "Value must be a finite number.");
            }

            if (number < spec.Min || number > spec.Max)
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, string.Format(CultureInfo.InvariantCulture, "Value must be between {0} and {1}: {2}", spec.Min, spec.Max, number));
            }

            if (spec.Step is > 0)
            {
                var steps = Math.Round((number - spec.Min) / spec.Step.Value, MidpointRounding.AwayFromZero);
                number = spec.Min + steps * spec.Step.Value;
                if (number > spec.Max)
                    number = spec.Max;
            }

            result = number;
            return DebugControlResult.Ok;
        }
    }
}
