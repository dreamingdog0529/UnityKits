using System;

namespace UnityKits.SignalRouter
{
    public readonly struct CompletionEvidenceKind : IEquatable<CompletionEvidenceKind>
    {
        private readonly string? _value;

        public CompletionEvidenceKind(string value)
        {
            _value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static CompletionEvidenceKind Applied => new CompletionEvidenceKind("Applied");

        public static CompletionEvidenceKind FrameCommitted => new CompletionEvidenceKind("FrameCommitted");

        public static CompletionEvidenceKind PostconditionSatisfied => new CompletionEvidenceKind("PostconditionSatisfied");

        public static CompletionEvidenceKind AdapterAcknowledged => new CompletionEvidenceKind("AdapterAcknowledged");

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default CompletionEvidenceKind carries no value.");

        public bool Equals(CompletionEvidenceKind other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is CompletionEvidenceKind other && Equals(other);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(CompletionEvidenceKind left, CompletionEvidenceKind right) => left.Equals(right);

        public static bool operator !=(CompletionEvidenceKind left, CompletionEvidenceKind right) => !left.Equals(right);
    }

    public sealed class CompletionEvidence : IEquatable<CompletionEvidence>
    {
        public CompletionEvidence(string profile, CompletionEvidenceKind kind, Digest payloadDigest = default, string profileVersion = ContractGrammar.DefaultVersion)
        {
            Profile = ContractGrammar.ValidateIdentifier(profile, nameof(profile));
            ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion));
            if (kind.IsDefault)
            {
                throw new ArgumentException("CompletionEvidence requires a non-default evidence kind.", nameof(kind));
            }

            Kind = kind;
            PayloadDigest = payloadDigest;
        }

        public static CompletionEvidence DefaultApplied { get; } = new CompletionEvidence(CapabilityDescriptor.DefaultCompletionProfile, CompletionEvidenceKind.Applied);

        public string Profile { get; }

        public string ProfileVersion { get; }

        public CompletionEvidenceKind Kind { get; }

        public Digest PayloadDigest { get; }

        public bool Equals(CompletionEvidence? other) => other != null && string.Equals(Profile, other.Profile, StringComparison.Ordinal) && string.Equals(ProfileVersion, other.ProfileVersion, StringComparison.Ordinal) && Kind.Equals(other.Kind) && PayloadDigest.Equals(other.PayloadDigest);

        public override bool Equals(object? obj) => Equals(obj as CompletionEvidence);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Profile), StringComparer.Ordinal.GetHashCode(ProfileVersion));
            hash = ContractGrammar.CombineHashes(hash, Kind.GetHashCode());
            return ContractGrammar.CombineHashes(hash, PayloadDigest.GetHashCode());
        }

        public override string ToString() => $"{Kind} per {Profile}@{ProfileVersion}";
    }
}
