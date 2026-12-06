using System;

namespace UnityKits.Movement.Inspector
{
    public enum InspectorButtonMode
    {
        Always = 0,
        EditModeOnly = 1,
        PlayModeOnly = 2,
    }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class InspectorButtonAttribute : Attribute
    {
        public InspectorButtonAttribute(string label = null)
        {
            Label = label;
        }

        public string Label { get; }

        public InspectorButtonMode Mode { get; set; } = InspectorButtonMode.Always;
    }
}
