using System;

namespace UnityKits.MasterSerializer;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterRequiredAttribute : Attribute { }
