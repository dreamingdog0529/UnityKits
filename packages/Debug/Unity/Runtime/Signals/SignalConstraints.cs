using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace UnityKits.Debug.Signals
{
    public readonly struct SignalRange : IEquatable<SignalRange>
    {
        public SignalRange(double min, double max, double? step = null)
        {
            if (double.IsNaN(min) || double.IsInfinity(min))
            {
                throw new ArgumentOutOfRangeException(nameof(min), min, "Min must be a finite number.");
            }

            if (double.IsNaN(max) || double.IsInfinity(max))
            {
                throw new ArgumentOutOfRangeException(nameof(max), max, "Max must be a finite number.");
            }

            if (min > max)
            {
                throw new ArgumentOutOfRangeException(nameof(max), max, "Max must be greater than or equal to Min.");
            }

            if (step.HasValue)
            {
                var stepValue = step.Value;
                if (double.IsNaN(stepValue) || double.IsInfinity(stepValue) || stepValue <= 0d)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(step),
                        stepValue,
                        "Step must be a positive finite number."
                    );
                }
            }

            Min = min == 0d ? 0d : min;
            Max = max == 0d ? 0d : max;
            Step = step;
        }

        public double Min { get; }

        public double Max { get; }

        public double? Step { get; }

        public bool Contains(double value) => !double.IsNaN(value) && value >= Min && value <= Max;

        public bool TryValidate(SignalValue value, out double number, [NotNullWhen(false)] out string? error)
        {
            if (!value.TryGetNumber(out number))
            {
                error = "Value must be a finite number.";
                return false;
            }

            if (!Contains(number))
            {
                error = $"Value {number.ToString("G", CultureInfo.InvariantCulture)} is outside range {this}.";
                return false;
            }

            error = null;
            return true;
        }

        public bool Equals(SignalRange other) =>
            Min.Equals(other.Min) && Max.Equals(other.Max) && Nullable.Equals(Step, other.Step);

        public override bool Equals(object? obj) => obj is SignalRange other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Min, Max, Step);

        public override string ToString()
        {
            var minText = Min.ToString("G", CultureInfo.InvariantCulture);
            var maxText = Max.ToString("G", CultureInfo.InvariantCulture);
            return Step.HasValue
                ? $"[{minText}, {maxText}] (step {Step.Value.ToString("G", CultureInfo.InvariantCulture)})"
                : $"[{minText}, {maxText}]";
        }

        public static bool operator ==(SignalRange left, SignalRange right) => left.Equals(right);

        public static bool operator !=(SignalRange left, SignalRange right) => !left.Equals(right);
    }

    public sealed class SignalOptions : IEquatable<SignalOptions>
    {
        private readonly HashSet<string> _lookup;

        public SignalOptions(IReadOnlyList<string> values)
        {
            if (values is null)
            {
                throw new ArgumentNullException(nameof(values));
            }

            if (values.Count == 0)
            {
                throw new ArgumentException("Options must contain at least one value.", nameof(values));
            }

            var list = new List<string>(values.Count);
            var lookup = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < values.Count; i++)
            {
                var item = values[i];
                if (string.IsNullOrWhiteSpace(item))
                {
                    throw new ArgumentException("Option values must not be null or whitespace.", nameof(values));
                }

                if (!lookup.Add(item))
                {
                    throw new ArgumentException($"Duplicate option value '{item}'.", nameof(values));
                }

                list.Add(item);
            }

            _lookup = lookup;
            Values = list.AsReadOnly();
        }

        public IReadOnlyList<string> Values { get; }

        public bool Contains(string value) => value is not null && _lookup.Contains(value);

        public bool TryValidate(SignalValue value, out string option, [NotNullWhen(false)] out string? error)
        {
            if (!value.TryGetString(out option))
            {
                error = "Value must be a string option.";
                return false;
            }

            if (!Contains(option))
            {
                error = $"Option '{option}' is not in the allowed options.";
                return false;
            }

            error = null;
            return true;
        }

        public bool Equals(SignalOptions? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }

            if (other is null || Values.Count != other.Values.Count)
            {
                return false;
            }

            for (var i = 0; i < Values.Count; i++)
            {
                if (!string.Equals(Values[i], other.Values[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as SignalOptions);

        public override int GetHashCode()
        {
            var hash = new HashCode();
            for (var i = 0; i < Values.Count; i++)
            {
                hash.Add(Values[i], StringComparer.Ordinal);
            }

            return hash.ToHashCode();
        }
    }
}
