using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.Debug
{
    public abstract class SelectControlBase : DebugControlBase
    {
        private static readonly IReadOnlyList<string> StringValueKinds = new[] { "string" };

        protected SelectControlBase(string id, SelectDefinition definition, string initialValue)
            : base(id)
        {
            SelectDefinition = definition ?? throw new ArgumentNullException(nameof(definition));

            if (!Contains(definition.Options, initialValue))
            {
                throw new ArgumentException($"Initial value is not one of the options: {initialValue}", nameof(initialValue));
            }

            Value = initialValue;

            var examples = new List<JsonElement>();
            foreach (var option in definition.Options)
            {
                if (examples.Count >= 2)
                    break;
                examples.Add(DebugControlValue.Of(option));
            }

            Examples = examples;
        }

        public SelectDefinition SelectDefinition { get; }

        public string Value { get; protected set; }

        protected override DebugControlKind Kind => DebugControlKind.Select;

        protected override DebugControlOperations Operations => DebugControlOperations.SetValue;

        protected override DebugControlDefinition? Definition => SelectDefinition;

        protected override IReadOnlyList<string> ValueKinds => StringValueKinds;

        protected override IReadOnlyList<JsonElement> Examples { get; }

        protected override JsonElement? CaptureValue() => DebugControlValue.Of(Value);

        public sealed override DebugControlResult TrySetValue(JsonElement value)
        {
            if (!Interactable)
                return NotInteractableResult();

            if (value.ValueKind != JsonValueKind.String)
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, "Value must be a string.");
            }

            var selected = value.GetString()!;
            if (!Contains(SelectDefinition.Options, selected))
            {
                return DebugControlResult.Fail(DebugControlResult.InvalidValue, $"Value must be one of the options: {selected}");
            }

            Value = selected;
            OnValueApplied(selected);
            return DebugControlResult.Ok;
        }

        protected virtual void OnValueApplied(string value) { }

        private static bool Contains(IReadOnlyList<string> options, string value)
        {
            foreach (var option in options)
            {
                if (string.Equals(option, value, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
