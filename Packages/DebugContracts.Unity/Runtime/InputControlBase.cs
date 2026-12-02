using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.DebugContracts
{
    public abstract class InputControlBase : DebugControlBase
    {
        private static readonly IReadOnlyList<string> ScalarValueKinds = new[] { "string", "number", "boolean" };

        private static readonly IReadOnlyList<JsonElement> ScalarExamples = new[] { DebugControlValue.Of("text") };

        protected InputControlBase(string id, string initialValue = "")
            : base(id)
        {
            Value = initialValue;
        }

        public string Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Input;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override IReadOnlyList<string> ValueKinds => ScalarValueKinds;

        protected override IReadOnlyList<JsonElement> Examples => ScalarExamples;

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            string text;
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    text = value.GetString()!;
                    break;
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                    text = value.GetRawText();
                    break;
                default:
                    return DebugControlResult.Fail(DebugControlResult.InvalidValue, "Value must be a string.");
            }

            Value = text;
            OnValueApplied(text);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(string value) { }
    }
}
