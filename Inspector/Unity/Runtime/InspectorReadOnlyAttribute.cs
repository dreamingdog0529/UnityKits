using System;
using UnityEngine;

namespace UnityKits.Inspector
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class InspectorReadOnlyAttribute : PropertyAttribute
    {
        public bool PlayModeOnly { get; set; }
    }
}
