using System;

namespace SignalRouter.Contracts
{
    public readonly struct SemanticFingerprint : IEquatable<SemanticFingerprint>
    {
        private readonly string? _value;

        public SemanticFingerprint(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException(
                "A default SemanticFingerprint carries no value."
            );

        public bool Equals(SemanticFingerprint other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) =>
            obj is SemanticFingerprint other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(SemanticFingerprint left, SemanticFingerprint right) =>
            left.Equals(right);

        public static bool operator !=(SemanticFingerprint left, SemanticFingerprint right) =>
            !left.Equals(right);
    }

    public readonly struct ArgumentDigest : IEquatable<ArgumentDigest>
    {
        private readonly string? _value;

        public ArgumentDigest(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default ArgumentDigest carries no value.");

        public bool Equals(ArgumentDigest other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ArgumentDigest other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(ArgumentDigest left, ArgumentDigest right) =>
            left.Equals(right);

        public static bool operator !=(ArgumentDigest left, ArgumentDigest right) =>
            !left.Equals(right);
    }

    public readonly struct RedactionPolicyId : IEquatable<RedactionPolicyId>
    {
        private readonly string? _value;

        public RedactionPolicyId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default RedactionPolicyId carries no value.");

        public bool Equals(RedactionPolicyId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RedactionPolicyId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(RedactionPolicyId left, RedactionPolicyId right) =>
            left.Equals(right);

        public static bool operator !=(RedactionPolicyId left, RedactionPolicyId right) =>
            !left.Equals(right);
    }

    public readonly struct SecurityDomainId : IEquatable<SecurityDomainId>
    {
        private readonly string? _value;

        public SecurityDomainId(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default SecurityDomainId carries no value.");

        public bool Equals(SecurityDomainId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is SecurityDomainId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(SecurityDomainId left, SecurityDomainId right) =>
            left.Equals(right);

        public static bool operator !=(SecurityDomainId left, SecurityDomainId right) =>
            !left.Equals(right);
    }
}
