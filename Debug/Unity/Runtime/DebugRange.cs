using System;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    public readonly struct DebugRange : IEquatable<DebugRange>
    {
        public DebugRange(double min, double max, double? step = null)
        {
            DebugFiniteValue.Require(min, nameof(min));
            DebugFiniteValue.Require(max, nameof(max));
            if (min > max)
            {
                throw new ArgumentOutOfRangeException(nameof(min), min, "Min must not exceed max.");
            }

            if (step.HasValue)
            {
                DebugFiniteValue.Require(step.Value, nameof(step));
                if (step.Value <= 0d)
                {
                    throw new ArgumentOutOfRangeException(nameof(step), step, "Step must be positive.");
                }
            }

            Min = min;
            Max = max;
            Step = step;
        }

        public double Min { get; }

        public double Max { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? Step { get; }

        public bool Equals(DebugRange other) =>
            Min.Equals(other.Min) && Max.Equals(other.Max) && Nullable.Equals(Step, other.Step);

        public override bool Equals(object? obj) => obj is DebugRange other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Min, Max, Step);

        public static bool operator ==(DebugRange left, DebugRange right) => left.Equals(right);

        public static bool operator !=(DebugRange left, DebugRange right) => !left.Equals(right);
    }
}
