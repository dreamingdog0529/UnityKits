using System;

namespace SignalRouter.Contracts
{
    public readonly struct UnevaluableReason : IEquatable<UnevaluableReason>
    {
        private readonly string? value;

        public UnevaluableReason(string value)
        {
            this.value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static UnevaluableReason Redacted => new UnevaluableReason("Redacted");

        public static UnevaluableReason OutOfScope => new UnevaluableReason("OutOfScope");

        public static UnevaluableReason Incompleteness => new UnevaluableReason("Incompleteness");

        public static UnevaluableReason UnsupportedContract =>
            new UnevaluableReason("UnsupportedContract");

        public static UnevaluableReason SourceUnavailable =>
            new UnevaluableReason("SourceUnavailable");

        public static UnevaluableReason Stale => new UnevaluableReason("Stale");

        public bool IsDefault => value == null;

        public string Value =>
            value
            ?? throw new InvalidOperationException("A default UnevaluableReason carries no value.");

        public bool IsCanonical =>
            Equals(Redacted)
            || Equals(OutOfScope)
            || Equals(Incompleteness)
            || Equals(UnsupportedContract)
            || Equals(SourceUnavailable)
            || Equals(Stale);

        public bool Equals(UnevaluableReason other) =>
            string.Equals(value, other.value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is UnevaluableReason other && Equals(other);

        public override int GetHashCode() =>
            value == null ? 0 : StringComparer.Ordinal.GetHashCode(value);

        public override string ToString() => value ?? "(default)";

        public static bool operator ==(UnevaluableReason left, UnevaluableReason right) =>
            left.Equals(right);

        public static bool operator !=(UnevaluableReason left, UnevaluableReason right) =>
            !left.Equals(right);
    }
}
