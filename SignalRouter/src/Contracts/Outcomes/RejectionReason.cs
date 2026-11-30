using System;

namespace SignalRouter.Contracts
{
    public readonly struct RejectionReason : IEquatable<RejectionReason>
    {
        private readonly string? _value;

        public RejectionReason(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static RejectionReason RequestIdConflict => new RejectionReason("RequestIdConflict");

        public static RejectionReason CapacityExhausted => new RejectionReason("CapacityExhausted");

        public static RejectionReason ReentrantDispatch => new RejectionReason("ReentrantDispatch");

        public static RejectionReason TargetNotFound => new RejectionReason("TargetNotFound");

        public static RejectionReason CapabilityUnavailable =>
            new RejectionReason("CapabilityUnavailable");

        public static RejectionReason PreconditionFailed =>
            new RejectionReason("PreconditionFailed");

        public static RejectionReason IncarnationMismatch =>
            new RejectionReason("IncarnationMismatch");

        public static RejectionReason UnkeyedTarget => new RejectionReason("UnkeyedTarget");

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default RejectionReason carries no value.");

        public bool IsCanonical =>
            Equals(RequestIdConflict)
            || Equals(CapacityExhausted)
            || Equals(ReentrantDispatch)
            || Equals(TargetNotFound)
            || Equals(CapabilityUnavailable)
            || Equals(PreconditionFailed)
            || Equals(IncarnationMismatch)
            || Equals(UnkeyedTarget);

        public bool Equals(RejectionReason other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RejectionReason other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(RejectionReason left, RejectionReason right) =>
            left.Equals(right);

        public static bool operator !=(RejectionReason left, RejectionReason right) =>
            !left.Equals(right);
    }
}
