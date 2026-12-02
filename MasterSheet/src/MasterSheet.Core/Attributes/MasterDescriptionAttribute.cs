using System;

namespace UnityKits.MasterSheet.Core;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterDescriptionAttribute(string description) : Attribute
{
    public string Description { get; } = description;

    public string Example { get; init; } = string.Empty;

    public string Hint { get; init; } = string.Empty;
}
