using System;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class CapabilityInvocation : IEquatable<CapabilityInvocation>
    {
        public CapabilityInvocation(CapabilityRef capability, TargetReference target, ArgumentDigest arguments)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default capability reference.", nameof(capability));
            }

            if (target.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default target reference.", nameof(target));
            }

            if (arguments.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default argument digest.", nameof(arguments));
            }

            Capability = capability;
            Target = target;
            Arguments = arguments;
        }

        public CapabilityRef Capability { get; }

        public TargetReference Target { get; }

        public ArgumentDigest Arguments { get; }

        public bool Equals(CapabilityInvocation? other) => other != null && Capability.Equals(other.Capability) && Target.Equals(other.Target) && Arguments.Equals(other.Arguments);

        public override bool Equals(object? obj) => Equals(obj as CapabilityInvocation);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Capability.GetHashCode(), Target.GetHashCode());
            return ContractGrammar.CombineHashes(hash, Arguments.GetHashCode());
        }

        public override string ToString() => $"{Capability} -> {Target}";
    }
}
