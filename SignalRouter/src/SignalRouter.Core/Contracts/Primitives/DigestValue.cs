using System;

namespace UnityKits.SignalRouter.Contracts
{
    public readonly struct DigestValue : IEquatable<DigestValue>
    {
        private readonly byte[]? _value;

        private DigestValue(byte[] value)
        {
            this._value = value;
        }

        public bool IsDefault => _value == null;

        public int Length => _value?.Length ?? 0;

        public static DigestValue From(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            if (bytes.Length == 0)
            {
                throw new ArgumentException("Digest must not be empty.", nameof(bytes));
            }

            var copy = new byte[bytes.Length];
            Array.Copy(bytes, copy, bytes.Length);
            return new DigestValue(copy);
        }

        public byte[] ToArray()
        {
            if (_value == null)
            {
                throw new InvalidOperationException("A default DigestValue carries no bytes.");
            }

            var copy = new byte[_value.Length];
            Array.Copy(_value, copy, _value.Length);
            return copy;
        }

        public bool Equals(DigestValue other)
        {
            if (_value == null || other._value == null)
            {
                return _value == other._value;
            }

            if (_value.Length != other._value.Length)
            {
                return false;
            }

            for (var i = 0; i < _value.Length; i++)
            {
                if (_value[i] != other._value[i])
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is DigestValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            if (_value == null)
            {
                return 0;
            }

            var hash = 17;
            foreach (var b in _value)
            {
                hash = ContractGrammar.CombineHashes(hash, b);
            }

            return hash;
        }

        public override string ToString()
        {
            if (_value == null)
            {
                return "(default)";
            }

            var characters = new char[_value.Length * 2];
            const string hex = "0123456789abcdef";
            for (var i = 0; i < _value.Length; i++)
            {
                characters[i * 2] = hex[_value[i] >> 4];
                characters[(i * 2) + 1] = hex[_value[i] & 0x0F];
            }

            return new string(characters);
        }

        public static bool operator ==(DigestValue left, DigestValue right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(DigestValue left, DigestValue right)
        {
            return !left.Equals(right);
        }
    }
}
