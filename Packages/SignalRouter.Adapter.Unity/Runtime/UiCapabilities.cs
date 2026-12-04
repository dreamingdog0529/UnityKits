using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Unity
{
    public static class UiCapabilities
    {
        public const string ContractVersion10 = ContractGrammar.DefaultVersion;

        public static readonly CapabilityId Invoke = new CapabilityId("ui.invoke");

        public static readonly CapabilityId SetValue = new CapabilityId("ui.set-value");

        public static readonly CapabilityId Close = new CapabilityId("ui.close");

        public const string AppliedProfile = "Applied";

        public const string FrameCommittedProfile = "FrameCommitted";

        public const string SetValueArgumentName = "value";

        public const string SetValueStringArgumentName = "value-string";

        public const string SetValueIntegerArgumentName = "value-integer";

        public const string SetValueFloatArgumentName = "value-float";

        public const string SetValueBooleanArgumentName = "value-boolean";

        public static CapabilityDescriptor InvokeDescriptor() => new CapabilityDescriptor(Invoke, ArgumentSchema.Empty, completionProfile: AppliedProfile, completionProfileVersion: ContractVersion10);

        public static CapabilityDescriptor CloseDescriptor() => new CapabilityDescriptor(Close, ArgumentSchema.Empty, completionProfile: AppliedProfile, completionProfileVersion: ContractVersion10);

        public static CapabilityDescriptor SetValueDescriptor() =>
            new CapabilityDescriptor(
                SetValue,
                new ArgumentSchema(
                    ImmutableArray.CreateRange(
                        new[]
                        {
                            new ArgumentField(SetValueStringArgumentName, FieldType.String, required: false, Sensitivity.Standard),
                            new ArgumentField(SetValueIntegerArgumentName, FieldType.Integer, required: false, Sensitivity.Standard),
                            new ArgumentField(SetValueFloatArgumentName, FieldType.Float, required: false, Sensitivity.Standard),
                            new ArgumentField(SetValueBooleanArgumentName, FieldType.Boolean, required: false, Sensitivity.Standard),
                        }
                    )
                ),
                completionProfile: AppliedProfile,
                completionProfileVersion: ContractVersion10
            );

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
            return payload.TryGetValue(SetValueStringArgumentName, out value)
                || payload.TryGetValue(SetValueIntegerArgumentName, out value)
                || payload.TryGetValue(SetValueFloatArgumentName, out value)
                || payload.TryGetValue(SetValueBooleanArgumentName, out value)
                || payload.TryGetValue(SetValueArgumentName, out value);
        }
    }
}
