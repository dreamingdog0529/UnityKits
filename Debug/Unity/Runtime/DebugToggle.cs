using System;
using System.Text.Json;

namespace UnityKits.Debug
{
    public sealed class DebugToggle : DebugValueControl<bool>
    {
        public DebugToggle(
            string id,
            Func<bool> getter,
            Action<bool> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, DebugControlKind.Toggle, getter, setter, label, isInteractable) { }

        protected override bool TryReadValue(JsonElement element, out bool value, out string? error)
        {
            if (element.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                value = false;
                error = "Value must be true or false.";
                return false;
            }

            value = element.GetBoolean();
            error = null;
            return true;
        }
    }
}
