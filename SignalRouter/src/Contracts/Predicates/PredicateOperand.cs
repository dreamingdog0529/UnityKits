using System;
using System.Diagnostics.CodeAnalysis;

namespace SignalRouter.Contracts
{
    public readonly struct ClauseId : IEquatable<ClauseId>
    {
        private readonly string? _value;

        public ClauseId(string value)
        {
            this._value = ContractGrammar.ValidateCode(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value ?? throw new InvalidOperationException("A default ClauseId carries no value.");

        public bool Equals(ClauseId other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ClauseId other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(ClauseId left, ClauseId right) => left.Equals(right);

        public static bool operator !=(ClauseId left, ClauseId right) => !left.Equals(right);
    }

    public readonly struct SecretReference : IEquatable<SecretReference>
    {
        private readonly string? _value;

        public SecretReference(string value)
        {
            this._value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value
            ?? throw new InvalidOperationException("A default SecretReference carries no value.");

        public bool Equals(SecretReference other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is SecretReference other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => "(secret)";

        public static bool operator ==(SecretReference left, SecretReference right) =>
            left.Equals(right);

        public static bool operator !=(SecretReference left, SecretReference right) =>
            !left.Equals(right);
    }

    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "String / Integer / Float はシリアライズされる値の種別名であり、形式の仕様として固定している"
    )]
    public enum PredicateOperandKind
    {
        String,
        Integer,
        Boolean,
        Float,

        SecretReference,
    }

    public readonly struct PredicateOperand : IEquatable<PredicateOperand>
    {
        private readonly FieldValue _literal;
        private readonly SecretReference _secret;

        private PredicateOperand(
            PredicateOperandKind kind,
            FieldValue literal,
            SecretReference secret
        )
        {
            Kind = kind;
            this._literal = literal;
            this._secret = secret;
        }

        public static PredicateOperand Of(string value) =>
            new PredicateOperand(PredicateOperandKind.String, FieldValue.Of(value), default);

        public static PredicateOperand Of(long value) =>
            new PredicateOperand(PredicateOperandKind.Integer, FieldValue.Of(value), default);

        public static PredicateOperand Of(bool value) =>
            new PredicateOperand(PredicateOperandKind.Boolean, FieldValue.Of(value), default);

        public static PredicateOperand Of(double value) =>
            new PredicateOperand(PredicateOperandKind.Float, FieldValue.Of(value), default);

        public static PredicateOperand OfSecret(SecretReference reference)
        {
            if (reference.IsDefault)
            {
                throw new ArgumentException(
                    "A secret operand requires a non-default reference.",
                    nameof(reference)
                );
            }

            return new PredicateOperand(PredicateOperandKind.SecretReference, default, reference);
        }

        public PredicateOperandKind Kind { get; }

        public bool IsDefault => _literal.IsDefault && _secret.IsDefault;

        public FieldValue Literal =>
            Kind != PredicateOperandKind.SecretReference && !_literal.IsDefault
                ? _literal
                : throw new InvalidOperationException("Only a literal operand carries a value.");

        public SecretReference Secret =>
            Kind == PredicateOperandKind.SecretReference
                ? _secret
                : throw new InvalidOperationException("Only a secret operand carries a reference.");

        public bool Equals(PredicateOperand other) =>
            Kind == other.Kind && _literal.Equals(other._literal) && _secret.Equals(other._secret);

        public override bool Equals(object? obj) => obj is PredicateOperand other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _literal.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _secret.GetHashCode());
        }

        public override string ToString() =>
            Kind == PredicateOperandKind.SecretReference ? "(secret)" : _literal.ToString();

        public static bool operator ==(PredicateOperand left, PredicateOperand right) =>
            left.Equals(right);

        public static bool operator !=(PredicateOperand left, PredicateOperand right) =>
            !left.Equals(right);
    }
}
