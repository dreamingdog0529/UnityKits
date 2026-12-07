using System;
using System.Text.Json;

namespace UnityKits.Debug
{
    public sealed class DebugInput : DebugValueControl<string>
    {
        public DebugInput(
            string id,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, DebugControlKind.Input, getter, setter, label, isInteractable) { }

        protected override bool TryReadValue(JsonElement element, out string value, out string? error)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    value = element.GetString()!;
                    error = null;
                    return true;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    value = element.GetRawText();
                    error = null;
                    return true;
                default:
                    value = string.Empty;
                    error = "Value must be a string or scalar literal.";
                    return false;
            }
        }

        protected override DebugControlResult Validate(ref string value)
        {
            if (value is null)
            {
                return DebugControlResult.Fail(DebugControlError.InvalidValue, "Value must not be null.");
            }

            return DebugControlResult.Ok;
        }
    }
}
