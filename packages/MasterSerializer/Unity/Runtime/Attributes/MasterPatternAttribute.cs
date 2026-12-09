using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterPatternAttribute : Attribute
{
    public MasterPatternAttribute(string pattern)
    {
        if (pattern == null)
        {
            throw new ArgumentNullException(nameof(pattern));
        }

        if (pattern.Length == 0)
        {
            throw new ArgumentException("Pattern must not be empty.", nameof(pattern));
        }

        Pattern = pattern;
    }

    public string Pattern { get; }
}
