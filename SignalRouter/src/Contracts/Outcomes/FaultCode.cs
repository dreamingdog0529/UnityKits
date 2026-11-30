using System;

namespace SignalRouter.Contracts
{
    public readonly struct FaultCode : IEquatable<FaultCode>
    {
        private readonly string? value;

        public FaultCode(string value)
        {
            this.value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public static FaultCode CompletionPostconditionNotSatisfied =>
            new FaultCode("CompletionPostconditionNotSatisfied");

        public static FaultCode EvidenceUnavailable => new FaultCode("EvidenceUnavailable");

        public bool IsDefault => value == null;

        public string Value =>
            value ?? throw new InvalidOperationException("A default FaultCode carries no value.");

        public bool IsReserved =>
            Equals(CompletionPostconditionNotSatisfied) || Equals(EvidenceUnavailable);

        public bool Equals(FaultCode other) =>
            string.Equals(value, other.value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is FaultCode other && Equals(other);

        public override int GetHashCode() =>
            value == null ? 0 : StringComparer.Ordinal.GetHashCode(value);

        public override string ToString() => value ?? "(default)";

        public static bool operator ==(FaultCode left, FaultCode right) => left.Equals(right);

        public static bool operator !=(FaultCode left, FaultCode right) => !left.Equals(right);
    }
}
