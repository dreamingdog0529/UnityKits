using System;

namespace UnityKits.MasterSheet.Core;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
public sealed class MasterRequiredAttribute : Attribute { }
