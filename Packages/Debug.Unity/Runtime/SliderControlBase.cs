using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace UnityKits.Debug
{
    public abstract class SliderControlBase : DebugControlBase
    {
        private static readonly IReadOnlyList<string> NumberValueKinds = new[] { "number" };

        protected SliderControlBase(string id, SliderDefinition definition, double initialValue)
            : base(id)
        {
            SliderDefinition = definition ?? throw new ArgumentNullException(nameof(definition));

            DebugFiniteValue.Require(initialValue, nameof(initialValue));
            if (initialValue < definition.Min || initialValue > definition.Max)
            {
                throw new ArgumentOutOfRangeException(nameof(initialValue), initialValue, "Initial value must be within the slider range.");
            }

            Value = initialValue;
            Examples = new[] { DebugControlValue.Of(definition.Min), DebugControlValue.Of(definition.Max) };
        }

        public SliderDefinition SliderDefinition { get; }

        public double Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Slider;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlDefinition? Definition => SliderDefinition;

        protected override IReadOnlyList<string> ValueKinds => NumberValueKinds;

        protected override IReadOnlyList<JsonElement> Examples { get; }

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            var result = TryNormalizeValue(value, SliderDefinition, out var normalized);
            if (!result.Success)
            {
                return result;
            }

            Value = normalized;
            OnValueApplied(normalized);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(double value) { }

        protected static DebugControlResult TryNormalizeValue(JsonElement value, SliderDefinition definition, out double result)
        {
            result = 0;

            if (definition is null)
                throw new ArgumentNullException(nameof(definition));

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || double.IsNaN(number) || double.IsInfinity(number))
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, "Value must be a finite number.");
            }

            if (number < definition.Min || number > definition.Max)
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, string.Format(CultureInfo.InvariantCulture, "Value must be between {0} and {1}: {2}", definition.Min, definition.Max, number));
            }

            if (definition.Step is > 0)
            {
                var steps = Math.Round((number - definition.Min) / definition.Step.Value, MidpointRounding.AwayFromZero);
                number = definition.Min + steps * definition.Step.Value;
                if (number > definition.Max)
                    number = definition.Max;
            }

            result = number;
            return DebugControlResult.Ok;
        }
    }
}
