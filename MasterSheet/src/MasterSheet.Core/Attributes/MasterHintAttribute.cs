using System;

namespace MasterSheet.Core;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterHintAttribute(string hint) : Attribute
{
    public string Hint { get; } = hint;
}
