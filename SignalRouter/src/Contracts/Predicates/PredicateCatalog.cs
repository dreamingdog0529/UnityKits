using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace SignalRouter.Contracts
{
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "String / Integer / Float はシリアライズされる値の種別名であり、形式の仕様として固定している"
    )]
    public enum FieldType
    {
        String,
        Integer,
        Boolean,
        Float,

        KeyedCollection,
    }

    public readonly struct FieldSchema : IEquatable<FieldSchema>
    {
        public FieldSchema(FieldPath path, FieldType type)
        {
            if (path.IsDefault)
            {
                throw new ArgumentException(
                    "FieldSchema requires a non-default path.",
                    nameof(path)
                );
            }

            Path = path;
            Type = type;
        }

        public FieldPath Path { get; }

        public FieldType Type { get; }

        public bool Equals(FieldSchema other) => Path.Equals(other.Path) && Type == other.Type;

        public override bool Equals(object? obj) => obj is FieldSchema other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Path.GetHashCode(), (int)Type);

        public override string ToString() => $"{Path}: {Type}";

        public static bool operator ==(FieldSchema left, FieldSchema right) => left.Equals(right);

        public static bool operator !=(FieldSchema left, FieldSchema right) => !left.Equals(right);
    }

    public sealed class PredicateCatalog
    {
        private readonly Dictionary<FieldPath, FieldType> _fields;

        public PredicateCatalog(ValueArray<FieldSchema> fields)
        {
            this._fields = new Dictionary<FieldPath, FieldType>();
            foreach (var field in fields)
            {
                if (this._fields.ContainsKey(field.Path))
                {
                    throw new ArgumentException(
                        "Catalog field paths must be unique.",
                        nameof(fields)
                    );
                }

                this._fields.Add(field.Path, field.Type);
            }

            Fields = fields;
        }

        public ValueArray<FieldSchema> Fields { get; }

        public bool TryGetType(FieldPath path, out FieldType type)
        {
            return _fields.TryGetValue(path, out type);
        }
    }
}
