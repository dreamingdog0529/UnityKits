using System;

namespace SignalRouter.Contracts
{
    public readonly struct CompletionEvidenceKind : IEquatable<CompletionEvidenceKind>
    {
        private readonly string? _value;

        public CompletionEvidenceKind(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static CompletionEvidenceKind Applied => new CompletionEvidenceKind("Applied");

        public static CompletionEvidenceKind FrameCommitted =>
            new CompletionEvidenceKind("FrameCommitted");

        public static CompletionEvidenceKind PostconditionSatisfied =>
            new CompletionEvidenceKind("PostconditionSatisfied");

        public static CompletionEvidenceKind AdapterAcknowledged =>
            new CompletionEvidenceKind("AdapterAcknowledged");

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default CompletionEvidenceKind carries no value."
            );

        public bool Equals(CompletionEvidenceKind other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is CompletionEvidenceKind other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(CompletionEvidenceKind left, CompletionEvidenceKind right) =>
            left.Equals(right);

        public static bool operator !=(CompletionEvidenceKind left, CompletionEvidenceKind right) =>
            !left.Equals(right);
    }

    public sealed class CompletionEvidence : IEquatable<CompletionEvidence>
    {
        public CompletionEvidence(
            CompletionProfileRef profile,
            CompletionEvidenceKind kind,
            DigestValue payloadDigest
        )
        {
            if (profile.IsDefault)
            {
                throw new ArgumentException(
                    "CompletionEvidence requires a non-default profile reference.",
                    nameof(profile)
                );
            }

            if (kind.IsDefault)
            {
                throw new ArgumentException(
                    "CompletionEvidence requires a non-default evidence kind.",
                    nameof(kind)
                );
            }

            Profile = profile;
            Kind = kind;
            PayloadDigest = payloadDigest;
        }

        public CompletionProfileRef Profile { get; }

        public CompletionEvidenceKind Kind { get; }

        public DigestValue PayloadDigest { get; }

        public bool Equals(CompletionEvidence? other) =>
            other != null
            && Profile.Equals(other.Profile)
            && Kind.Equals(other.Kind)
            && PayloadDigest.Equals(other.PayloadDigest);

        public override bool Equals(object? obj) => Equals(obj as CompletionEvidence);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(Profile.GetHashCode(), Kind.GetHashCode());
            return ContractGrammar.CombineHashes(hash, PayloadDigest.GetHashCode());
        }

        public override string ToString() => $"{Kind} per {Profile}";
    }
}
