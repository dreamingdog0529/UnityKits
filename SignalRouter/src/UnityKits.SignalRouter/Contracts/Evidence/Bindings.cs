using System;

namespace UnityKits.SignalRouter
{
    public readonly struct CompletionBinding : IEquatable<CompletionBinding>
    {
        public CompletionBinding(CapabilityId capability, string profile, string profileVersion = ContractGrammar.DefaultVersion)
        {
            if (capability.IsDefault)
            {
                throw new ArgumentException("CompletionBinding requires a non-default capability.", nameof(capability));
            }

            Capability = capability;
            Profile = ContractGrammar.ValidateIdentifier(profile, nameof(profile));
            ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion));
        }

        public CapabilityId Capability { get; }

        public string Profile { get; }

        public string ProfileVersion { get; }

        public bool Equals(CompletionBinding other) => Capability.Equals(other.Capability) && string.Equals(Profile, other.Profile, StringComparison.Ordinal) && string.Equals(ProfileVersion, other.ProfileVersion, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is CompletionBinding other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Capability.GetHashCode(), StringComparer.Ordinal.GetHashCode(Profile));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(ProfileVersion));
        }

        public override string ToString() => $"{Capability} -> {Profile}@{ProfileVersion}";

        public static bool operator ==(CompletionBinding left, CompletionBinding right) => left.Equals(right);

        public static bool operator !=(CompletionBinding left, CompletionBinding right) => !left.Equals(right);
    }

    public readonly struct StateSourceBinding : IEquatable<StateSourceBinding>
    {
        public StateSourceBinding(string key, string contractId, string contractVersion = ContractGrammar.DefaultVersion)
        {
            Key = ContractGrammar.ValidateIdentifier(key, nameof(key));
            ContractId = ContractGrammar.ValidateIdentifier(contractId, nameof(contractId));
            ContractVersion = ContractGrammar.ValidateVersion(contractVersion, nameof(contractVersion));
        }

        public string Key { get; }

        public string ContractId { get; }

        public string ContractVersion { get; }

        public bool Equals(StateSourceBinding other) => string.Equals(Key, other.Key, StringComparison.Ordinal) && string.Equals(ContractId, other.ContractId, StringComparison.Ordinal) && string.Equals(ContractVersion, other.ContractVersion, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is StateSourceBinding other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Key), StringComparer.Ordinal.GetHashCode(ContractId));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(ContractVersion));
        }

        public override string ToString() => $"{Key} -> {ContractId}@{ContractVersion}";

        public static bool operator ==(StateSourceBinding left, StateSourceBinding right) => left.Equals(right);

        public static bool operator !=(StateSourceBinding left, StateSourceBinding right) => !left.Equals(right);
    }
}
