using System;
using UnityEngine;

namespace UnityKits.Movement.Inspector
{
    [AttributeUsage(AttributeTargets.Field, AllowMultiple = false, Inherited = true)]
    public sealed class SubclassSelectorAttribute : PropertyAttribute
    {
        public bool AllowNull { get; set; } = true;

        public bool PreserveValues { get; set; } = true;
    }
}
