using System;

namespace SignalRouter.Contracts
{
    public readonly struct IncomparableReason : IEquatable<IncomparableReason>
    {
        private readonly string? _value;

        public IncomparableReason(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static IncomparableReason UnsupportedProfileVersion =>
            new IncomparableReason("UnsupportedProfileVersion");

        public static IncomparableReason Incompleteness => new IncomparableReason("Incompleteness");

        public static IncomparableReason UnknownMandatoryExtension =>
            new IncomparableReason("UnknownMandatoryExtension");

        public static IncomparableReason MissingMigration =>
            new IncomparableReason("MissingMigration");

        public static IncomparableReason Contamination => new IncomparableReason("Contamination");

        public static IncomparableReason CancellationTiming =>
            new IncomparableReason("CancellationTiming");

        public static IncomparableReason TemporalPredicate =>
            new IncomparableReason("TemporalPredicate");

        public static IncomparableReason PredicateFault => new IncomparableReason("PredicateFault");

        public static IncomparableReason FromUnevaluable(UnevaluableReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "Cannot map a default UnevaluableReason.",
                    nameof(reason)
                );
            }

            return new IncomparableReason(reason.Value);
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default IncomparableReason carries no value."
            );

        public bool IsCanonical
        {
            get
            {
                if (
                    Equals(UnsupportedProfileVersion)
                    || Equals(Incompleteness)
                    || Equals(UnknownMandatoryExtension)
                    || Equals(MissingMigration)
                    || Equals(Contamination)
                    || Equals(CancellationTiming)
                    || Equals(TemporalPredicate)
                    || Equals(PredicateFault)
                )
                {
                    return true;
                }

                return _value != null && new UnevaluableReason(_value).IsCanonical;
            }
        }

        public bool Equals(IncomparableReason other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is IncomparableReason other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(IncomparableReason left, IncomparableReason right) =>
            left.Equals(right);

        public static bool operator !=(IncomparableReason left, IncomparableReason right) =>
            !left.Equals(right);
    }
}
