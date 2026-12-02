using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Contracts;

namespace UnityKits.SignalRouter.Adapter.Unity
{
    public static class UiCapabilities
    {
        public static readonly ContractVersion ContractVersion10 = new ContractVersion(1, 0);

        public static readonly CapabilityContractRef Invoke = new CapabilityContractRef(new CapabilityContractId("ui.invoke"), ContractVersion10);

        public static readonly CapabilityContractRef SetValue = new CapabilityContractRef(new CapabilityContractId("ui.set-value"), ContractVersion10);

        public static readonly CapabilityContractRef Close = new CapabilityContractRef(new CapabilityContractId("ui.close"), ContractVersion10);

        public static readonly CompletionProfileRef AppliedProfile = new CompletionProfileRef(new CompletionProfileId("Applied"), ContractVersion10);

        public static readonly CompletionProfileRef FrameCommittedProfile = new CompletionProfileRef(new CompletionProfileId("FrameCommitted"), ContractVersion10);

        public const string SetValueStringArgumentName = "value-string";

        public const string SetValueIntegerArgumentName = "value-integer";

        public const string SetValueFloatArgumentName = "value-float";

        public const string SetValueBooleanArgumentName = "value-boolean";

        public static CapabilityContractDescriptor InvokeDescriptor() => new CapabilityContractDescriptor(Invoke, ArgumentSchema.Empty, null, AppliedProfile, null);

        public static CapabilityContractDescriptor CloseDescriptor() => new CapabilityContractDescriptor(Close, ArgumentSchema.Empty, null, AppliedProfile, null);

        public static CapabilityContractDescriptor SetValueDescriptor() => new CapabilityContractDescriptor(SetValue, new ArgumentSchema(ImmutableArray.CreateRange(new[] { new ArgumentField(SetValueStringArgumentName, FieldType.String, required: false, Sensitivity.Standard), new ArgumentField(SetValueIntegerArgumentName, FieldType.Integer, required: false, Sensitivity.Standard), new ArgumentField(SetValueFloatArgumentName, FieldType.Float, required: false, Sensitivity.Standard), new ArgumentField(SetValueBooleanArgumentName, FieldType.Boolean, required: false, Sensitivity.Standard) })), null, AppliedProfile, null);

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
