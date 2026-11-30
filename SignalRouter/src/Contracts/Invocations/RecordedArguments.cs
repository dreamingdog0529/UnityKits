using System;

namespace SignalRouter.Contracts
{
    public readonly struct RecordedArgument : IEquatable<RecordedArgument>
    {
        private readonly string? _name;
        private readonly FieldValue _value;
        private readonly SecretReference _secret;
        private readonly ArgumentDigest _secretDigest;

        private RecordedArgument(
            string name,
            FieldValue value,
            SecretReference secret,
            ArgumentDigest secretDigest
        )
        {
            this._name = name;
            this._value = value;
            this._secret = secret;
            this._secretDigest = secretDigest;
        }

        public static RecordedArgument OfValue(string name, FieldValue value)
        {
            ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (value.IsDefault)
            {
                throw new ArgumentException(
                    "A recorded value argument requires a non-default FieldValue (use Null explicitly).",
                    nameof(value)
                );
            }

            return new RecordedArgument(name, value, default, default);
        }

        public static RecordedArgument OfSecret(
            string name,
            SecretReference reference,
            ArgumentDigest valueDigest
        )
        {
            ContractGrammar.ValidateIdentifier(name, nameof(name));
            if (reference.IsDefault)
            {
                throw new ArgumentException(
                    "A recorded secret argument requires a non-default reference.",
                    nameof(reference)
                );
            }

            if (valueDigest.IsDefault)
            {
                throw new ArgumentException(
                    "A recorded secret argument requires the keyed value digest.",
                    nameof(valueDigest)
                );
            }

            return new RecordedArgument(name, default, reference, valueDigest);
        }

        public bool IsDefault => _name == null;

        public string Name =>
            _name
            ?? throw new InvalidOperationException("A default RecordedArgument carries no name.");

        public bool IsSecret => _name != null && !_secret.IsDefault;

        public FieldValue Value =>
            _name != null && _secret.IsDefault
                ? _value
                : throw new InvalidOperationException(
                    "Only a value argument carries a FieldValue."
                );

        public SecretReference Secret =>
            IsSecret
                ? _secret
                : throw new InvalidOperationException(
                    "Only a secret argument carries a reference."
                );

        public ArgumentDigest SecretValueDigest =>
            IsSecret
                ? _secretDigest
                : throw new InvalidOperationException(
                    "Only a secret argument carries a value digest."
                );

        public bool Equals(RecordedArgument other) =>
            string.Equals(_name, other._name, StringComparison.Ordinal)
            && _value.Equals(other._value)
            && _secret.Equals(other._secret)
            && _secretDigest.Equals(other._secretDigest);

        public override bool Equals(object? obj) => obj is RecordedArgument other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(
                _name == null ? 0 : StringComparer.Ordinal.GetHashCode(_name),
                _value.GetHashCode()
            );
            hash = ContractGrammar.CombineHashes(hash, _secret.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _secretDigest.GetHashCode());
        }

        public override string ToString() =>
            _name == null ? "(default)"
            : IsSecret ? _name + "=(secret)"
            : _name + "=" + _value;

        public static bool operator ==(RecordedArgument left, RecordedArgument right) =>
            left.Equals(right);

        public static bool operator !=(RecordedArgument left, RecordedArgument right) =>
            !left.Equals(right);
    }

    public sealed class RecordedArguments : IEquatable<RecordedArguments>
    {
        public RecordedArguments(ValueArray<RecordedArgument> fields)
        {
            for (var index = 0; index < fields.Count; index++)
            {
                if (fields[index].IsDefault)
                {
                    throw new ArgumentException(
                        "Recorded arguments must not contain default entries.",
                        nameof(fields)
                    );
                }

                if (index > 0)
                {
                    var comparison = string.CompareOrdinal(
                        fields[index - 1].Name,
                        fields[index].Name
                    );
                    if (comparison > 0)
                    {
                        throw new ArgumentException(
                            "Recorded arguments must be in ordinal name order.",
                            nameof(fields)
                        );
                    }

                    if (comparison == 0)
                    {
                        throw new ArgumentException(
                            "Recorded argument names must be unique.",
                            nameof(fields)
                        );
                    }
                }
            }

            Fields = fields;
        }

        public static RecordedArguments Empty { get; } =
            new RecordedArguments(ValueArray<RecordedArgument>.Empty);

        public ValueArray<RecordedArgument> Fields { get; }

        public bool Equals(RecordedArguments? other)
        {
            if (other == null || Fields.Count != other.Fields.Count)
            {
                return false;
            }

            for (var index = 0; index < Fields.Count; index++)
            {
                if (!Fields[index].Equals(other.Fields[index]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as RecordedArguments);

        public override int GetHashCode()
        {
            var hash = Fields.Count;
            for (var index = 0; index < Fields.Count; index++)
            {
                hash = ContractGrammar.CombineHashes(hash, Fields[index].GetHashCode());
            }

            return hash;
        }
    }
}
