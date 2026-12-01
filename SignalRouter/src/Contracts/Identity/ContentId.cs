using System;

namespace SignalRouter.Contracts
{
    public readonly struct ContentId : IEquatable<ContentId>
    {
        private readonly string? _digestAlgorithmId;

        public ContentId(
            string digestAlgorithmId,
            int canonicalRepresentationVersion,
            DigestValue digest
        )
        {
            this._digestAlgorithmId = ContractGrammar.ValidateIdentifier(
                digestAlgorithmId,
                nameof(digestAlgorithmId)
            );
            if (canonicalRepresentationVersion < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(canonicalRepresentationVersion),
                    "Canonical representation version must be at least 1."
                );
            }

            if (digest.IsDefault)
            {
                throw new ArgumentException(
                    "ContentId requires a non-default digest.",
                    nameof(digest)
                );
            }

            CanonicalRepresentationVersion = canonicalRepresentationVersion;
            Digest = digest;
        }

        public bool IsDefault => _digestAlgorithmId == null;

        public string DigestAlgorithmId =>
            _digestAlgorithmId
            ?? throw new InvalidOperationException("A default ContentId carries no value.");

        public int CanonicalRepresentationVersion { get; }

        public DigestValue Digest { get; }

        public bool Equals(ContentId other) =>
            string.Equals(_digestAlgorithmId, other._digestAlgorithmId, StringComparison.Ordinal)
            && CanonicalRepresentationVersion == other.CanonicalRepresentationVersion
            && Digest.Equals(other.Digest);

        public override bool Equals(object? obj) => obj is ContentId other && Equals(other);

        public override int GetHashCode()
        {
            var hash =
                _digestAlgorithmId == null
                    ? 0
                    : StringComparer.Ordinal.GetHashCode(_digestAlgorithmId);
            hash = ContractGrammar.CombineHashes(hash, CanonicalRepresentationVersion);
            return ContractGrammar.CombineHashes(hash, Digest.GetHashCode());
        }

        public override string ToString() =>
            IsDefault
                ? "(default)"
                : $"{_digestAlgorithmId}@{CanonicalRepresentationVersion}:{Digest}";

        public static bool operator ==(ContentId left, ContentId right) => left.Equals(right);

        public static bool operator !=(ContentId left, ContentId right) => !left.Equals(right);
    }
}
