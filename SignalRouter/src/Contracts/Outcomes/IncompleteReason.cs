using System;

namespace SignalRouter.Contracts
{
    public readonly struct IncompleteReason : IEquatable<IncompleteReason>
    {
        private readonly string? value;

        public IncompleteReason(string value)
        {
            this.value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static IncompleteReason SizeLimit => new IncompleteReason("SizeLimit");

        public static IncompleteReason ExternalMutation => new IncompleteReason("ExternalMutation");

        public static IncompleteReason SinkFault => new IncompleteReason("SinkFault");

        public static IncompleteReason ContractChanged => new IncompleteReason("ContractChanged");

        public static IncompleteReason UnkeyedTarget => new IncompleteReason("UnkeyedTarget");

        public static IncompleteReason IncarnationChanged =>
            new IncompleteReason("IncarnationChanged");

        public bool IsDefault => value == null;

        public string Value =>
            value
            ?? throw new InvalidOperationException("A default IncompleteReason carries no value.");

        public bool IsCanonical =>
            Equals(SizeLimit)
            || Equals(ExternalMutation)
            || Equals(SinkFault)
            || Equals(ContractChanged)
            || Equals(UnkeyedTarget)
            || Equals(IncarnationChanged);

        public bool Equals(IncompleteReason other) =>
            string.Equals(value, other.value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is IncompleteReason other && Equals(other);

        public override int GetHashCode() =>
            value == null ? 0 : StringComparer.Ordinal.GetHashCode(value);

        public override string ToString() => value ?? "(default)";

        public static bool operator ==(IncompleteReason left, IncompleteReason right) =>
            left.Equals(right);

        public static bool operator !=(IncompleteReason left, IncompleteReason right) =>
            !left.Equals(right);
    }
}
