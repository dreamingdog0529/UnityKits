using System;

namespace UnityKits.SignalRouter
{
    public sealed class CapabilityInvocation : IEquatable<CapabilityInvocation>
    {
        public CapabilityInvocation(CapabilityId capability, TargetReference target, Digest argumentDigest)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default capability.", nameof(capability));
            }

            if (target.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default target reference.", nameof(target));
            }

            if (argumentDigest.IsDefault)
            {
                throw new ArgumentException("CapabilityInvocation requires a non-default argument digest.", nameof(argumentDigest));
            }

            Capability = capability;
            Target = target;
            ArgumentDigest = argumentDigest;
        }

        public CapabilityId Capability { get; }

        public TargetReference Target { get; }

        public Digest ArgumentDigest { get; }

        public bool Equals(CapabilityInvocation? other) => other != null && Capability.Equals(other.Capability) && Target.Equals(other.Target) && ArgumentDigest.Equals(other.ArgumentDigest);

        public override bool Equals(object? obj) => Equals(obj as CapabilityInvocation);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Capability.GetHashCode(), Target.GetHashCode());
            return ContractGrammar.CombineHashes(hash, ArgumentDigest.GetHashCode());
        }

        public override string ToString() => $"{Capability} -> {Target}";
    }
}
