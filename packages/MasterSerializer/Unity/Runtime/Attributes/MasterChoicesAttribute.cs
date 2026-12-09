using System;
using System.Collections.Generic;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterChoicesAttribute : Attribute
{
    public MasterChoicesAttribute(params string[] values)
    {
        Values = values ?? throw new ArgumentNullException(nameof(values));
    }

    public IReadOnlyList<string> Values { get; }
}
