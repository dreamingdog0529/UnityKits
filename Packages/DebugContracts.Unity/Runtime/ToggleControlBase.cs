using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.DebugContracts
{
    public abstract class ToggleControlBase : DebugControlBase
    {
        private static readonly IReadOnlyList<string> BooleanValueKinds = new[] { "boolean" };

        private static readonly IReadOnlyList<JsonElement> BooleanExamples = new[] { DebugControlValue.Of(true), DebugControlValue.Of(false) };

        protected ToggleControlBase(string id, bool initialValue = false)
            : base(id)
        {
            Value = initialValue;
        }

        public bool Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Toggle;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override IReadOnlyList<string> ValueKinds => BooleanValueKinds;

        protected override IReadOnlyList<JsonElement> Examples => BooleanExamples;

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, "Value must be true or false.");
            }

            Value = value.GetBoolean();
            OnValueApplied(Value);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(bool value) { }
    }
}
