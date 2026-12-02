using System;

namespace UnityKits.MasterSheet.Core;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterReferenceAttribute(Type referencedType) : Attribute
{
    public Type ReferencedType { get; } = referencedType ?? throw new ArgumentNullException(nameof(referencedType));
}
