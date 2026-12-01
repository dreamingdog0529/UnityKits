using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace SignalRouter.Contracts
{
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "String / Integer / Float はシリアライズされる値の種別名であり、形式の仕様として固定している"
    )]
    public enum FieldValueKind
    {
        String,
        Integer,
        Boolean,
        Float,

        Null,
    }

    public readonly struct FieldValue : IEquatable<FieldValue>
    {
        private readonly string? _stringValue;
        private readonly long _integerValue;
        private readonly bool _booleanValue;
        private readonly double _floatValue;
        private readonly bool _initialized;

        private FieldValue(FieldValueKind kind, string? s, long i, bool b, double f)
        {
            Kind = kind;
            _stringValue = s;
            _integerValue = i;
            _booleanValue = b;
            _floatValue = f;
            _initialized = true;
        }

        public FieldValueKind Kind { get; }

        public bool IsDefault => !_initialized;

        public static FieldValue Null => new FieldValue(FieldValueKind.Null, null, 0, false, 0);

        public static FieldValue Of(string value)
        {
            ContractGrammar.ValidateScalarText(value, nameof(value));
            return new FieldValue(FieldValueKind.String, value, 0, false, 0);
        }

        public static FieldValue Of(long value) =>
            new FieldValue(FieldValueKind.Integer, null, value, false, 0);

        public static FieldValue Of(bool value) =>
            new FieldValue(FieldValueKind.Boolean, null, 0, value, 0);

        public static FieldValue Of(double value)
        {
            if (double.IsNaN(value))
            {
                throw new ArgumentException("Field values must not be NaN.", nameof(value));
            }

            return new FieldValue(FieldValueKind.Float, null, 0, false, value);
        }

        public string AsString =>
            Kind == FieldValueKind.String
                ? _stringValue!
                : throw new InvalidOperationException("Not a string value.");

        public long AsInteger =>
            Kind == FieldValueKind.Integer
                ? _integerValue
                : throw new InvalidOperationException("Not an integer value.");

        public bool AsBoolean =>
            Kind == FieldValueKind.Boolean
                ? _booleanValue
                : throw new InvalidOperationException("Not a boolean value.");

        public double AsFloat =>
            Kind == FieldValueKind.Float
                ? _floatValue
                : throw new InvalidOperationException("Not a float value.");

        public bool Equals(FieldValue other) =>
            _initialized == other._initialized
            && Kind == other.Kind
            && string.Equals(_stringValue, other._stringValue, StringComparison.Ordinal)
            && _integerValue == other._integerValue
            && _booleanValue == other._booleanValue
            && _floatValue.Equals(other._floatValue);

        public override bool Equals(object? obj) => obj is FieldValue other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, _initialized ? 1 : 0);
            hash = ContractGrammar.CombineHashes(
                hash,
                _stringValue == null ? 0 : StringComparer.Ordinal.GetHashCode(_stringValue)
            );
            hash = ContractGrammar.CombineHashes(hash, _integerValue.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, _booleanValue ? 1 : 0);
            return ContractGrammar.CombineHashes(hash, _floatValue.GetHashCode());
        }

        public override string ToString()
        {
            if (!_initialized)
            {
                return "(default)";
            }

            switch (Kind)
            {
                case FieldValueKind.String:
                    return _stringValue!;
                case FieldValueKind.Integer:
                    return _integerValue.ToString(CultureInfo.InvariantCulture);
                case FieldValueKind.Boolean:
                    return _booleanValue ? "true" : "false";
                case FieldValueKind.Float:
                    return _floatValue.ToString("R", CultureInfo.InvariantCulture);
                default:
                    return "null";
            }
        }

        public static bool operator ==(FieldValue left, FieldValue right) => left.Equals(right);

        public static bool operator !=(FieldValue left, FieldValue right) => !left.Equals(right);
    }

    public readonly struct NamedField : IEquatable<NamedField>
    {
        public NamedField(string name, FieldValue value)
        {
            Name = ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (value.IsDefault)
            {
                throw new ArgumentException(
                    "NamedField requires a non-default value.",
                    nameof(value)
                );
            }

            Value = value;
        }

        public string Name { get; }

        public FieldValue Value { get; }

        public bool IsDefault => Name == null;

        public bool Equals(NamedField other) =>
            string.Equals(Name, other.Name, StringComparison.Ordinal) && Value.Equals(other.Value);

        public override bool Equals(object? obj) => obj is NamedField other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(
                StringComparer.Ordinal.GetHashCode(Name),
                Value.GetHashCode()
            );

        public override string ToString() => $"{Name}={Value}";

        public static bool operator ==(NamedField left, NamedField right) => left.Equals(right);

        public static bool operator !=(NamedField left, NamedField right) => !left.Equals(right);
    }
}
