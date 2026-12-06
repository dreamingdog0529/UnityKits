using System;

namespace UnityKits.Movement.Inspector
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class InspectorGroupAttribute : Attribute
    {
        public InspectorGroupAttribute(string groupName)
        {
            GroupName = string.IsNullOrWhiteSpace(groupName) ? "General" : groupName;
        }

        public string GroupName { get; }

        public bool Foldable { get; set; } = true;

        public bool DefaultExpanded { get; set; } = true;
    }
}
