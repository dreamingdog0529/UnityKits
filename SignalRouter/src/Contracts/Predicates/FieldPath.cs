using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public readonly struct FieldPath : IEquatable<FieldPath>
    {
        private const char Separator = '/';
        private readonly string? _value;

        public FieldPath(string value)
        {
            ContractGrammar.ValidateIdentifier(value, nameof(value));
            if (value[0] == Separator || value[value.Length - 1] == Separator)
            {
                throw new ArgumentException(
                    "A field path must not start or end with a separator.",
                    nameof(value)
                );
            }

            if (value.Contains("//"))
            {
                throw new ArgumentException(
                    "A field path must not contain empty segments.",
                    nameof(value)
                );
            }

            this._value = value;
        }

        public bool IsDefault => _value == null;

        public string Value =>
            _value ?? throw new InvalidOperationException("A default FieldPath carries no value.");

        public SegmentEnumerable Segments => new SegmentEnumerable(Value);

        public int SegmentCount
        {
            get
            {
                var text = Value;
                var count = 1;
                foreach (var character in text)
                {
                    if (character == Separator)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public bool IsSegmentPrefixOf(FieldPath path)
        {
            var prefixValue = Value;
            var pathValue = path.Value;
            if (prefixValue.Length > pathValue.Length)
            {
                return false;
            }

            if (!pathValue.AsSpan().StartsWith(prefixValue.AsSpan(), StringComparison.Ordinal))
            {
                return false;
            }

            return pathValue.Length == prefixValue.Length
                || pathValue[prefixValue.Length] == Separator;
        }

        public readonly ref struct SegmentEnumerable
        {
            private readonly ReadOnlySpan<char> _value;

            internal SegmentEnumerable(string value)
            {
                this._value = value.AsSpan();
            }

            public SegmentEnumerator GetEnumerator() => new SegmentEnumerator(_value);
        }

        public ref struct SegmentEnumerator
        {
            private ReadOnlySpan<char> _remaining;
            private ReadOnlySpan<char> _current;
            private bool _finished;

            internal SegmentEnumerator(ReadOnlySpan<char> value)
            {
                _remaining = value;
                _current = default;
                _finished = false;
            }

            public ReadOnlySpan<char> Current => _current;

            public bool MoveNext()
            {
                if (_finished)
                {
                    return false;
                }

                var separator = _remaining.IndexOf(Separator);
                if (separator < 0)
                {
                    _current = _remaining;
                    _remaining = default;
                    _finished = true;
                    return true;
                }

                _current = _remaining.Slice(0, separator);
                _remaining = _remaining.Slice(separator + 1);
                return true;
            }
        }

        public bool Equals(FieldPath other) =>
            string.Equals(_value, other._value, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is FieldPath other && Equals(other);

        public override int GetHashCode() =>
            _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator ==(FieldPath left, FieldPath right) => left.Equals(right);

        public static bool operator !=(FieldPath left, FieldPath right) => !left.Equals(right);
    }
}
