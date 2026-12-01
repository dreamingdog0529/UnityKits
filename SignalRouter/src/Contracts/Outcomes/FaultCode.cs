using System;

namespace SignalRouter.Contracts
{
    public readonly struct FaultCode : IEquatable<FaultCode>
    {
        private readonly string? _value;

        public FaultCode(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static FaultCode CompletionPostconditionNotSatisfied =>
            new FaultCode("CompletionPostconditionNotSatisfied");

        public static FaultCode EvidenceUnavailable => new FaultCode("EvidenceUnavailable");

        public bool IsDefault => _value == null;

        public string Value =>
            _value ?? throw new InvalidOperationException("A default FaultCode carries no value.");

        public bool IsReserved =>
            Equals(CompletionPostconditionNotSatisfied) || Equals(EvidenceUnavailable);

        public bool Equals(FaultCode other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is FaultCode other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(FaultCode left, FaultCode right) => left.Equals(right);

        public static bool operator !=(FaultCode left, FaultCode right) => !left.Equals(right);
    }
}
