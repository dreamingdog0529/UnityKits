using System;
using System.Globalization;
using System.Security.Cryptography;

namespace UnityKits.SignalRouter
{
    public readonly record struct NodeId : IComparable<NodeId>
    {
        private readonly string? _value;

        public NodeId(string value)
        {
            _value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default NodeId carries no value.");

        public static NodeId Parse(string value) => new NodeId(value);

        public static bool TryParse(string? value, out NodeId result)
        {
            if (ContractGrammar.IsValidIdentifier(value))
            {
                result = new NodeId(value!);
                return true;
            }

            result = default;
            return false;
        }

        public int CompareTo(NodeId other) => string.CompareOrdinal(_value, other._value);

        public bool Equals(NodeId other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator <(NodeId left, NodeId right) => left.CompareTo(right) < 0;

        public static bool operator <=(NodeId left, NodeId right) => left.CompareTo(right) <= 0;

        public static bool operator >(NodeId left, NodeId right) => left.CompareTo(right) > 0;

        public static bool operator >=(NodeId left, NodeId right) => left.CompareTo(right) >= 0;
    }

    public readonly record struct CapabilityId : IComparable<CapabilityId>
    {
        private readonly string? _value;

        public CapabilityId(string value)
        {
            _value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default CapabilityId carries no value.");

        public static CapabilityId Parse(string value) => new CapabilityId(value);

        public static bool TryParse(string? value, out CapabilityId result)
        {
            if (ContractGrammar.IsValidIdentifier(value))
            {
                result = new CapabilityId(value!);
                return true;
            }

            result = default;
            return false;
        }

        public int CompareTo(CapabilityId other) => string.CompareOrdinal(_value, other._value);

        public bool Equals(CapabilityId other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator <(CapabilityId left, CapabilityId right) => left.CompareTo(right) < 0;

        public static bool operator <=(CapabilityId left, CapabilityId right) => left.CompareTo(right) <= 0;

        public static bool operator >(CapabilityId left, CapabilityId right) => left.CompareTo(right) > 0;

        public static bool operator >=(CapabilityId left, CapabilityId right) => left.CompareTo(right) >= 0;
    }

    public readonly record struct OperationId : IComparable<OperationId>
    {
        private readonly string? _value;

        public OperationId(string value)
        {
            _value = ContractGrammar.ValidateIdentifier(value, nameof(value));
        }

        public bool IsDefault => _value == null;

        public string Value => _value ?? throw new InvalidOperationException("A default OperationId carries no value.");

        public static OperationId Parse(string value) => new OperationId(value);

        public static bool TryParse(string? value, out OperationId result)
        {
            if (ContractGrammar.IsValidIdentifier(value))
            {
                result = new OperationId(value!);
                return true;
            }

            result = default;
            return false;
        }

        public int CompareTo(OperationId other) => string.CompareOrdinal(_value, other._value);

        public bool Equals(OperationId other) => string.Equals(_value, other._value, StringComparison.Ordinal);

        public override int GetHashCode() => _value == null ? 0 : StringComparer.Ordinal.GetHashCode(_value);

        public override string ToString() => _value ?? "(default)";

        public static bool operator <(OperationId left, OperationId right) => left.CompareTo(right) < 0;

        public static bool operator <=(OperationId left, OperationId right) => left.CompareTo(right) <= 0;

        public static bool operator >(OperationId left, OperationId right) => left.CompareTo(right) > 0;

        public static bool operator >=(OperationId left, OperationId right) => left.CompareTo(right) >= 0;
    }

    public readonly record struct Digest : IComparable<Digest>
    {
        public const string Sha256Algorithm = "sha256";
        private const string HexDigits = "0123456789abcdef";

        private readonly string? _algorithm;
        private readonly byte[]? _bytes;

        private Digest(string algorithm, byte[] bytes)
        {
            _algorithm = algorithm;
            _bytes = bytes;
        }

        public bool IsDefault => _bytes == null || _algorithm == null;

        public string Algorithm => _algorithm ?? throw new InvalidOperationException("A default Digest carries no algorithm.");

        public int Length => _bytes?.Length ?? 0;

        public static Digest FromBytes(ReadOnlySpan<byte> bytes, string algorithm = Sha256Algorithm)
        {
            var validatedAlgorithm = ContractGrammar.ValidateIdentifier(algorithm, nameof(algorithm));
            if (bytes.Length == 0)
            {
                throw new ArgumentException("Digest must not be empty.", nameof(bytes));
            }

            var copy = bytes.ToArray();
            return new Digest(validatedAlgorithm, copy);
        }

        public static Digest From(byte[] bytes, string algorithm = Sha256Algorithm)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            return FromBytes(bytes.AsSpan(), algorithm);
        }

        public static Digest Sha256(ReadOnlySpan<byte> data)
        {
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(data.ToArray());
            return new Digest(Sha256Algorithm, hash);
        }

        public static Digest Sha256(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            using var sha = SHA256.Create();
            return new Digest(Sha256Algorithm, sha.ComputeHash(data));
        }

        public static Digest FromHex(string hex, string algorithm = Sha256Algorithm)
        {
            if (hex == null)
            {
                throw new ArgumentNullException(nameof(hex));
            }

            if (!TryDecodeHex(hex, out var bytes))
            {
                throw new FormatException("Digest hex must be a non-empty even-length hexadecimal string.");
            }

            var validatedAlgorithm = ContractGrammar.ValidateIdentifier(algorithm, nameof(algorithm));
            return new Digest(validatedAlgorithm, bytes);
        }

        public static Digest Parse(string value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            if (!TryParse(value, out var digest))
            {
                throw new FormatException("Invalid digest format. Expected '<hex>' or '<algorithm>:<hex>'.");
            }

            return digest;
        }

        public static bool TryParse(string? value, out Digest result)
        {
            result = default;
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            var colon = value!.IndexOf(':');
            string algorithm;
            string hex;
            if (colon >= 0)
            {
                algorithm = value.Substring(0, colon);
                hex = value.Substring(colon + 1);
                if (!ContractGrammar.IsValidIdentifier(algorithm))
                {
                    return false;
                }
            }
            else
            {
                algorithm = Sha256Algorithm;
                hex = value;
            }

            if (!TryDecodeHex(hex, out var bytes))
            {
                return false;
            }

            result = new Digest(algorithm, bytes);
            return true;
        }

        public byte[] ToArray()
        {
            if (_bytes == null)
            {
                throw new InvalidOperationException("A default Digest carries no bytes.");
            }

            var copy = new byte[_bytes.Length];
            Array.Copy(_bytes, copy, _bytes.Length);
            return copy;
        }

        internal ReadOnlySpan<byte> AsSpan() => _bytes == null ? ReadOnlySpan<byte>.Empty : _bytes.AsSpan();

        public string ToHex()
        {
            if (_bytes == null)
            {
                throw new InvalidOperationException("A default Digest carries no bytes.");
            }

            var characters = new char[_bytes.Length * 2];
            for (var i = 0; i < _bytes.Length; i++)
            {
                characters[i * 2] = HexDigits[_bytes[i] >> 4];
                characters[(i * 2) + 1] = HexDigits[_bytes[i] & 0x0F];
            }

            return new string(characters);
        }

        public int CompareTo(Digest other)
        {
            if (IsDefault && other.IsDefault)
            {
                return 0;
            }

            if (IsDefault)
            {
                return -1;
            }

            if (other.IsDefault)
            {
                return 1;
            }

            var algorithmComparison = string.CompareOrdinal(_algorithm, other._algorithm);
            if (algorithmComparison != 0)
            {
                return algorithmComparison;
            }

            var left = _bytes!;
            var right = other._bytes!;
            var shared = Math.Min(left.Length, right.Length);
            for (var i = 0; i < shared; i++)
            {
                if (left[i] != right[i])
                {
                    return left[i].CompareTo(right[i]);
                }
            }

            return left.Length.CompareTo(right.Length);
        }

        public bool Equals(Digest other)
        {
            if (IsDefault || other.IsDefault)
            {
                return IsDefault && other.IsDefault;
            }

            return string.Equals(_algorithm, other._algorithm, StringComparison.Ordinal) && _bytes!.AsSpan().SequenceEqual(other._bytes!.AsSpan());
        }

        public override int GetHashCode()
        {
            if (IsDefault)
            {
                return 0;
            }

            var hash = StringComparer.Ordinal.GetHashCode(_algorithm!);
            var bytes = _bytes!;
            for (var i = 0; i < bytes.Length; i++)
            {
                hash = ContractGrammar.CombineHashes(hash, bytes[i]);
            }

            return hash;
        }

        public override string ToString() => IsDefault ? "(default)" : string.Concat(_algorithm, ":", ToHex());

        public static bool operator <(Digest left, Digest right) => left.CompareTo(right) < 0;

        public static bool operator <=(Digest left, Digest right) => left.CompareTo(right) <= 0;

        public static bool operator >(Digest left, Digest right) => left.CompareTo(right) > 0;

        public static bool operator >=(Digest left, Digest right) => left.CompareTo(right) >= 0;

        private static bool TryDecodeHex(string hex, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            if (hex.Length == 0 || (hex.Length & 1) != 0)
            {
                return false;
            }

            var buffer = new byte[hex.Length / 2];
            for (var i = 0; i < buffer.Length; i++)
            {
                var high = HexNibble(hex[i * 2]);
                var low = HexNibble(hex[(i * 2) + 1]);
                if (high < 0 || low < 0)
                {
                    return false;
                }

                buffer[i] = (byte)((high << 4) | low);
            }

            bytes = buffer;
            return true;
        }

        private static int HexNibble(char c)
        {
            if (c >= '0' && c <= '9')
            {
                return c - '0';
            }

            if (c >= 'a' && c <= 'f')
            {
                return 10 + (c - 'a');
            }

            if (c >= 'A' && c <= 'F')
            {
                return 10 + (c - 'A');
            }

            return -1;
        }
    }
}
