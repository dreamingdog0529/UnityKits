using System;

namespace UnityKits.MasterSheet.Core;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterPatternAttribute(string pattern) : Attribute
{
    public string Pattern { get; } = pattern;
}
