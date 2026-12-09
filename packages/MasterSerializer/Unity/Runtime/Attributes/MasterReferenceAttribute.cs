using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterReferenceAttribute : Attribute
{
    public MasterReferenceAttribute(Type targetTableType, string? targetColumn = null)
    {
        TargetTableType = targetTableType ?? throw new ArgumentNullException(nameof(targetTableType));
        TargetColumn = targetColumn;
    }

    public Type TargetTableType { get; }

    public string? TargetColumn { get; }
}
