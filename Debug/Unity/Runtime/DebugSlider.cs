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

        public override DebugControlSnapshot CaptureSnapshot()
        {
            TryCaptureState(out var isInteractable, out var value, out var error);
            return new DebugControlSnapshot(
                Id,
                Label,
                Kind,
                isInteractable,
                canInvoke: false,
                canSetValue: true,
                value: value,
                range: Range,
                error: error
            );
        }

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
                var step = Range.Step.Value;
                var rawSteps = (value - Range.Min) / step;
                if (!double.IsNaN(rawSteps) && !double.IsInfinity(rawSteps))
                {
                    var steps = Math.Round(rawSteps, MidpointRounding.AwayFromZero);
                    var snapped = Range.Min + steps * step;
                    if (!double.IsNaN(snapped) && !double.IsInfinity(snapped))
                        value = snapped;
                }

                if (value < Range.Min)
                    value = Range.Min;
                else if (value > Range.Max)
                    value = Range.Max;
            }

            return DebugControlResult.Ok;
        }
    }
}
