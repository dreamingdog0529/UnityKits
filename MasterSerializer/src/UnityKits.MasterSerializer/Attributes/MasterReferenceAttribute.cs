using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterReferenceAttribute(Type targetTableType, string? targetColumn = null) : Attribute
{
    public Type TargetTableType { get; } = targetTableType ?? throw new ArgumentNullException(nameof(targetTableType));

    public string? TargetColumn { get; } = targetColumn;
}
