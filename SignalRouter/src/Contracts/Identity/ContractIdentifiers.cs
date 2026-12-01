using System;

namespace SignalRouter.Contracts
{
    public readonly struct CapabilityContractId : IEquatable<CapabilityContractId>
    {
        private readonly string? _value;

        public CapabilityContractId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default CapabilityContractId carries no value."
            );

        public bool Equals(CapabilityContractId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is CapabilityContractId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(CapabilityContractId left, CapabilityContractId right) =>
            left.Equals(right);

        public static bool operator !=(CapabilityContractId left, CapabilityContractId right) =>
            !left.Equals(right);
    }

    public readonly struct CompletionProfileId : IEquatable<CompletionProfileId>
    {
        private readonly string? _value;

        public CompletionProfileId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default CompletionProfileId carries no value."
            );

        public bool Equals(CompletionProfileId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is CompletionProfileId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(CompletionProfileId left, CompletionProfileId right) =>
            left.Equals(right);

        public static bool operator !=(CompletionProfileId left, CompletionProfileId right) =>
            !left.Equals(right);
    }

    public readonly struct ViewContractId : IEquatable<ViewContractId>
    {
        private readonly string? _value;

        public ViewContractId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default ViewContractId carries no value.");

        public bool Equals(ViewContractId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ViewContractId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(ViewContractId left, ViewContractId right) =>
            left.Equals(right);

        public static bool operator !=(ViewContractId left, ViewContractId right) =>
            !left.Equals(right);
    }

    public readonly struct StateSourceContractId : IEquatable<StateSourceContractId>
    {
        private readonly string? _value;

        public StateSourceContractId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default StateSourceContractId carries no value."
            );

        public bool Equals(StateSourceContractId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is StateSourceContractId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(StateSourceContractId left, StateSourceContractId right) =>
            left.Equals(right);

        public static bool operator !=(StateSourceContractId left, StateSourceContractId right) =>
            !left.Equals(right);
    }

    public readonly struct PredicateContractId : IEquatable<PredicateContractId>
    {
        private readonly string? _value;

        public PredicateContractId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default PredicateContractId carries no value."
            );

        public bool Equals(PredicateContractId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is PredicateContractId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(PredicateContractId left, PredicateContractId right) =>
            left.Equals(right);

        public static bool operator !=(PredicateContractId left, PredicateContractId right) =>
            !left.Equals(right);
    }

    public readonly struct ReplayComparisonProfileId : IEquatable<ReplayComparisonProfileId>
    {
        private readonly string? _value;

        public ReplayComparisonProfileId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default ReplayComparisonProfileId carries no value."
            );

        public bool Equals(ReplayComparisonProfileId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is ReplayComparisonProfileId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(
            ReplayComparisonProfileId left,
            ReplayComparisonProfileId right
        ) => left.Equals(right);

        public static bool operator !=(
            ReplayComparisonProfileId left,
            ReplayComparisonProfileId right
        ) => !left.Equals(right);
    }
}
