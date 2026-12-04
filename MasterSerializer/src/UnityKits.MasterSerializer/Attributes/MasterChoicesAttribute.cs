using System;
using System.Collections.Generic;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterChoicesAttribute(params string[] values) : Attribute
{
    public IReadOnlyList<string> Values { get; } = values ?? throw new ArgumentNullException(nameof(values));
}
