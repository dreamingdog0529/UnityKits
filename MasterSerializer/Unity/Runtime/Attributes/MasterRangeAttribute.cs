using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterRangeAttribute : Attribute
{
    public MasterRangeAttribute(double min, double max)
    {
        if (double.IsNaN(min))
        {
            throw new ArgumentOutOfRangeException(nameof(min), min, "Minimum value must not be NaN.");
        }

        if (double.IsNaN(max))
        {
            throw new ArgumentOutOfRangeException(nameof(max), max, "Maximum value must not be NaN.");
        }

        if (min > max)
        {
            throw new ArgumentOutOfRangeException(
                nameof(min),
                min,
                $"Minimum value ({min}) must not be greater than maximum value ({max})."
            );
        }

        Min = min;
        Max = max;
    }

    public double Min { get; }

    public double Max { get; }
}
