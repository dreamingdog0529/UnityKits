using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterDescriptionAttribute(string description) : Attribute
{
    public string Description { get; } = description ?? throw new ArgumentNullException(nameof(description));

    public string? Example { get; init; }

    public string? Hint { get; init; }
}
