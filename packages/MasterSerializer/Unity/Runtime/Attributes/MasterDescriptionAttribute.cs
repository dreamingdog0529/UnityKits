using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterDescriptionAttribute : Attribute
{
    public MasterDescriptionAttribute(string description)
    {
        Description = description ?? throw new ArgumentNullException(nameof(description));
    }

    public string Description { get; }

    public string? Example { get; init; }

    public string? Hint { get; init; }
}
