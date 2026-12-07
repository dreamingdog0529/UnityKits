using System;
using System.Globalization;
using System.Text.Json;

namespace UnityKits.Debug
{
    public sealed class DebugSlider : DebugValueControl<double>
    {
        public DebugSlider(
            string id,
            DebugRange range,
            Func<double> getter,
            Action<double> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, DebugControlKind.Slider, getter, setter, label, isInteractable)
        {
            Range = range;
        }

        public DebugSlider(
            string id,
            double min,
            double max,
            Func<double> getter,
            Action<double> setter,
            double? step = null,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : this(id, new DebugRange(min, max, step), getter, setter, label, isInteractable) { }

        public DebugRange Range { get; }

        public override DebugControlSnapshot CaptureSnapshot() =>
            new(
                Id,
                Label,
                Kind,
                IsInteractable,
                canInvoke: false,
                canSetValue: true,
                value: CaptureValue(),
                range: Range
            );

        protected override bool TryReadValue(JsonElement element, out double value, out string? error)
        {
            if (
                element.ValueKind != JsonValueKind.Number
                || !element.TryGetDouble(out var number)
                || double.IsNaN(number)
                || double.IsInfinity(number)
            )
            {
                value = 0d;
                error = "Value must be a finite number.";
                return false;
            }

            value = number;
            error = null;
            return true;
        }

        protected override DebugControlResult Validate(ref double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                return DebugControlResult.Fail(DebugControlError.InvalidValue, "Value must be a finite number.");
            }

            if (value < Range.Min || value > Range.Max)
            {
                return DebugControlResult.Fail(
                    DebugControlError.InvalidValue,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Value must be between {0} and {1}: {2}",
                        Range.Min,
                        Range.Max,
                        value
                    )
                );
            }

            if (Range.Step is > 0d)
            {
                var steps = Math.Round((value - Range.Min) / Range.Step.Value, MidpointRounding.AwayFromZero);
                value = Range.Min + steps * Range.Step.Value;
                if (value > Range.Max)
                    value = Range.Max;
            }

            return DebugControlResult.Ok;
        }
    }
}
