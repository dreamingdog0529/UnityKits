using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public static class UiCapabilities
    {
        public static readonly ContractVersion ContractVersion10 = new ContractVersion(1, 0);

        public static readonly CapabilityRef Invoke = new CapabilityRef(new CapabilityId("ui.invoke"), ContractVersion10);

        public static readonly CapabilityRef SetValue = new CapabilityRef(new CapabilityId("ui.set-value"), ContractVersion10);

        public static readonly CapabilityRef Close = new CapabilityRef(new CapabilityId("ui.close"), ContractVersion10);

        public static readonly CompletionProfileRef AppliedProfile = new CompletionProfileRef(new CompletionProfileId("Applied"), ContractVersion10);

        public static readonly CompletionProfileRef FrameCommittedProfile = new CompletionProfileRef(new CompletionProfileId("FrameCommitted"), ContractVersion10);

        public const string SetValueStringArgumentName = "value-string";

        public const string SetValueIntegerArgumentName = "value-integer";

        public const string SetValueFloatArgumentName = "value-float";

        public const string SetValueBooleanArgumentName = "value-boolean";

        public static CapabilityDescriptor InvokeDescriptor() => new CapabilityDescriptor(Invoke, ArgumentSchema.Empty, null, AppliedProfile, null);

        public static CapabilityDescriptor CloseDescriptor() => new CapabilityDescriptor(Close, ArgumentSchema.Empty, null, AppliedProfile, null);

        public static CapabilityDescriptor SetValueDescriptor() => new CapabilityDescriptor(SetValue, new ArgumentSchema(ImmutableArray.CreateRange(new[] { new ArgumentField(SetValueStringArgumentName, FieldType.String, required: false, Sensitivity.Standard), new ArgumentField(SetValueIntegerArgumentName, FieldType.Integer, required: false, Sensitivity.Standard), new ArgumentField(SetValueFloatArgumentName, FieldType.Float, required: false, Sensitivity.Standard), new ArgumentField(SetValueBooleanArgumentName, FieldType.Boolean, required: false, Sensitivity.Standard) })), null, AppliedProfile, null);

        public static InvocationPayload SetValuePayload(FieldValue value)
        {
            if (value.IsDefault)
            {
                throw new ArgumentException("A set-value payload requires a non-default value.", nameof(value));
            }

            string name;
            switch (value.Kind)
            {
                case FieldValueKind.Integer:
                    name = SetValueIntegerArgumentName;
                    break;
                case FieldValueKind.Float:
                    name = SetValueFloatArgumentName;
                    break;
                case FieldValueKind.Boolean:
                    name = SetValueBooleanArgumentName;
                    break;
                default:
                    name = SetValueStringArgumentName;
                    break;
            }

            return new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField(name, value) }));
        }

        public static bool TryGetSetValue(InvocationPayload payload, out FieldValue value)
        {
            return payload.TryGetValue(SetValueStringArgumentName, out value) || payload.TryGetValue(SetValueIntegerArgumentName, out value) || payload.TryGetValue(SetValueFloatArgumentName, out value) || payload.TryGetValue(SetValueBooleanArgumentName, out value);
        }
    }
}
