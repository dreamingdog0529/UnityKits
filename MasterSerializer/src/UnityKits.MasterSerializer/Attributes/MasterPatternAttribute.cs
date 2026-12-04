using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterPatternAttribute(string pattern) : Attribute
{
    public string Pattern { get; } = pattern ?? throw new ArgumentNullException(nameof(pattern));
}
