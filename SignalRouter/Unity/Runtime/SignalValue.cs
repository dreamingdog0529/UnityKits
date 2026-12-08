using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Identifies the underlying value type stored in a <see cref="SignalValue"/>.
    /// </summary>
    public enum SignalValueKind
    {
        /// <summary>Represents a null or absent value.</summary>
        Null = 0,

        /// <summary>Represents a boolean value.</summary>
        Boolean = 1,

        /// <summary>Represents a 64-bit signed integer value.</summary>
        Int64 = 2,

        /// <summary>Represents a double-precision floating-point value.</summary>
        Double = 3,

        /// <summary>Represents a string value.</summary>
        String = 4,
    }

    /// <summary>
    /// Represents a lightweight discriminated union of JSON-compatible scalar values used in SignalRouter commands and snapshots.
    /// </summary>
    [JsonConverter(typeof(SignalValueJsonConverter))]
    public readonly struct SignalValue : IEquatable<SignalValue>
    {
        private readonly bool _boolValue;
        private readonly long _int64Value;
        private readonly double _doubleValue;
        private readonly string? _stringValue;

        private SignalValue(
            SignalValueKind kind,
            bool boolValue = false,
            long int64Value = 0,
            double doubleValue = 0,
            string? stringValue = null
        )
        {
            Kind = kind;
            _boolValue = boolValue;
            _int64Value = int64Value;
            _doubleValue = doubleValue;
            _stringValue = stringValue;
        }

        /// <summary>Gets a <see cref="SignalValue"/> representing <c>null</c>.</summary>
        public static SignalValue Null => default;

        /// <summary>Gets the kind of value stored in this instance.</summary>
        public SignalValueKind Kind { get; }

        /// <summary>Gets a value indicating whether this instance represents <c>null</c>.</summary>
        public bool IsNull => Kind == SignalValueKind.Null;

        /// <summary>Creates a <see cref="SignalValue"/> from a boolean.</summary>
        public static SignalValue From(bool value) => new SignalValue(SignalValueKind.Boolean, boolValue: value);

        /// <summary>Creates a <see cref="SignalValue"/> from a 32-bit signed integer.</summary>
        public static SignalValue From(int value) => new SignalValue(SignalValueKind.Int64, int64Value: value);

        /// <summary>Creates a <see cref="SignalValue"/> from a 64-bit signed integer.</summary>
        public static SignalValue From(long value) => new SignalValue(SignalValueKind.Int64, int64Value: value);

        /// <summary>Creates a <see cref="SignalValue"/> from a finite double-precision floating-point number.</summary>
        public static SignalValue From(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "SignalValue does not allow NaN or Infinity.");
            }

            return new SignalValue(SignalValueKind.Double, doubleValue: value == 0.0 ? 0.0 : value);
        }

        /// <summary>Creates a <see cref="SignalValue"/> from a string, or <see cref="Null"/> when <paramref name="value"/> is <c>null</c>.</summary>
        public static SignalValue From(string? value) =>
            value is null ? Null : new SignalValue(SignalValueKind.String, stringValue: value);

        /// <summary>Attempts to read the stored value as a boolean.</summary>
        public bool TryGetBoolean(out bool value)
        {
            if (Kind == SignalValueKind.Boolean)
            {
                value = _boolValue;
                return true;
            }

            value = false;
            return false;
        }

        /// <summary>Attempts to read the stored value as a 64-bit signed integer.</summary>
        public bool TryGetInt64(out long value)
        {
            if (Kind == SignalValueKind.Int64)
            {
                value = _int64Value;
                return true;
            }

            value = 0;
            return false;
        }

        /// <summary>Attempts to read the stored value as a double-precision floating-point number.</summary>
        public bool TryGetDouble(out double value)
        {
            switch (Kind)
            {
                case SignalValueKind.Double:
                    value = _doubleValue;
                    return true;
                case SignalValueKind.Int64:
                    value = _int64Value;
                    return true;
                default:
                    value = 0;
                    return false;
            }
        }

        /// <summary>Attempts to read the stored value as a string.</summary>
        public bool TryGetString(out string value)
        {
            if (Kind == SignalValueKind.String && _stringValue is not null)
            {
                value = _stringValue;
                return true;
            }

            value = string.Empty;
            return false;
        }

        /// <summary>Gets the stored boolean value or throws <see cref="InvalidOperationException"/>.</summary>
        public bool GetBoolean() =>
            TryGetBoolean(out var value) ? value : throw new InvalidOperationException("Value is not a Boolean.");

        /// <summary>Gets the stored 64-bit integer value or throws <see cref="InvalidOperationException"/>.</summary>
        public long GetInt64() =>
            TryGetInt64(out var value) ? value : throw new InvalidOperationException("Value is not an Int64.");

        /// <summary>Gets the stored numeric value as a double or throws <see cref="InvalidOperationException"/>.</summary>
        public double GetDouble() =>
            TryGetDouble(out var value) ? value : throw new InvalidOperationException("Value is not a number.");

        /// <summary>Gets the stored string value or throws <see cref="InvalidOperationException"/>.</summary>
        public string GetString() =>
            TryGetString(out var value) ? value : throw new InvalidOperationException("Value is not a String.");

        /// <summary>
        /// Converts a <see cref="JsonElement"/> into a <see cref="SignalValue"/>.
        /// </summary>
        public static SignalValue FromJson(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return Null;
                case JsonValueKind.True:
                    return From(true);
                case JsonValueKind.False:
                    return From(false);
                case JsonValueKind.Number:
                    if (element.TryGetInt64(out var int64Value))
                    {
                        return From(int64Value);
                    }

                    if (
                        element.TryGetDouble(out var doubleValue)
                        && !double.IsNaN(doubleValue)
                        && !double.IsInfinity(doubleValue)
                    )
                    {
                        return From(doubleValue);
                    }

                    throw new FormatException("SignalValue does not allow non-finite numbers.");
                case JsonValueKind.String:
                    return From(element.GetString());
                default:
                    throw new FormatException(
                        "SignalValue supports only JSON null, boolean, number, or string values."
                    );
            }
        }

        /// <summary>
        /// Parses a string into a <see cref="SignalValue"/>, interpreting JSON scalar literals when applicable and otherwise preserving the raw string.
        /// </summary>
        public static SignalValue Parse(string text)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            var span = text.AsSpan().Trim();
            if (span.IsEmpty)
            {
                return From(text);
            }

            if (span.SequenceEqual("true".AsSpan()))
            {
                return From(true);
            }

            if (span.SequenceEqual("false".AsSpan()))
            {
                return From(false);
            }

            if (span.SequenceEqual("null".AsSpan()))
            {
                return Null;
            }

            var first = span[0];
            if (first != '"' && first != '-' && (first < '0' || first > '9'))
            {
                return From(text);
            }

            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                {
                    return From(text);
                }

                return FromJson(doc.RootElement);
            }
            catch (JsonException)
            {
                return From(text);
            }
            catch (FormatException)
            {
                return From(text);
            }
            catch (ArgumentOutOfRangeException)
            {
                return From(text);
            }
        }

        /// <summary>Writes this value to a <see cref="Utf8JsonWriter"/>.</summary>
        public void WriteTo(Utf8JsonWriter writer)
        {
            if (writer is null)
            {
                throw new ArgumentNullException(nameof(writer));
            }

            switch (Kind)
            {
                case SignalValueKind.Null:
                    writer.WriteNullValue();
                    break;
                case SignalValueKind.Boolean:
                    writer.WriteBooleanValue(_boolValue);
                    break;
                case SignalValueKind.Int64:
                    writer.WriteNumberValue(_int64Value);
                    break;
                case SignalValueKind.Double:
                    writer.WriteNumberValue(_doubleValue);
                    break;
                case SignalValueKind.String:
                    writer.WriteStringValue(_stringValue);
                    break;
            }
        }

        /// <inheritdoc />
        public bool Equals(SignalValue other)
        {
            if (Kind != other.Kind)
            {
                return false;
            }

            return Kind switch
            {
                SignalValueKind.Null => true,
                SignalValueKind.Boolean => _boolValue == other._boolValue,
                SignalValueKind.Int64 => _int64Value == other._int64Value,
                SignalValueKind.Double => BitConverter.DoubleToInt64Bits(_doubleValue)
                    == BitConverter.DoubleToInt64Bits(other._doubleValue),
                SignalValueKind.String => string.Equals(_stringValue, other._stringValue, StringComparison.Ordinal),
                _ => false,
            };
        }

        /// <inheritdoc />
        public override bool Equals(object? obj) => obj is SignalValue other && Equals(other);

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Kind switch
            {
                SignalValueKind.Null => 0,
                SignalValueKind.Boolean => HashCode.Combine(Kind, _boolValue),
                SignalValueKind.Int64 => HashCode.Combine(Kind, _int64Value),
                SignalValueKind.Double => HashCode.Combine(Kind, BitConverter.DoubleToInt64Bits(_doubleValue)),
                SignalValueKind.String => HashCode.Combine(
                    Kind,
                    _stringValue is null ? 0 : StringComparer.Ordinal.GetHashCode(_stringValue)
                ),
                _ => 0,
            };
        }

        /// <summary>Determines whether two <see cref="SignalValue"/> instances are equal.</summary>
        public static bool operator ==(SignalValue left, SignalValue right) => left.Equals(right);

        /// <summary>Determines whether two <see cref="SignalValue"/> instances are not equal.</summary>
        public static bool operator !=(SignalValue left, SignalValue right) => !left.Equals(right);

        /// <inheritdoc />
        public override string ToString()
        {
            return Kind switch
            {
                SignalValueKind.Null => "null",
                SignalValueKind.Boolean => _boolValue ? "true" : "false",
                SignalValueKind.Int64 => _int64Value.ToString(CultureInfo.InvariantCulture),
                SignalValueKind.Double => _doubleValue.ToString("R", CultureInfo.InvariantCulture),
                SignalValueKind.String => _stringValue ?? string.Empty,
                _ => string.Empty,
            };
        }

        internal static bool NumericEquals(SignalValue left, SignalValue right)
        {
            if (left.Equals(right))
            {
                return true;
            }

            if (left.Kind == SignalValueKind.Int64 && right.Kind == SignalValueKind.Double)
            {
                return Int64EqualsDouble(left._int64Value, right._doubleValue);
            }

            if (left.Kind == SignalValueKind.Double && right.Kind == SignalValueKind.Int64)
            {
                return Int64EqualsDouble(right._int64Value, left._doubleValue);
            }

            if (left.Kind == SignalValueKind.Double && right.Kind == SignalValueKind.Double)
            {
                return left._doubleValue == right._doubleValue;
            }

            return false;
        }

        private static bool Int64EqualsDouble(long int64Value, double doubleValue)
        {
            if (doubleValue < -9223372036854775808.0 || doubleValue >= 9223372036854775808.0)
            {
                return false;
            }

            if (Math.Truncate(doubleValue) != doubleValue)
            {
                return false;
            }

            var truncated = (long)doubleValue;
            return (double)truncated == doubleValue && int64Value == truncated;
        }
    }

    internal sealed class SignalValueJsonConverter : JsonConverter<SignalValue>
    {
        public override SignalValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Null:
                    return SignalValue.Null;
                case JsonTokenType.True:
                    return SignalValue.From(true);
                case JsonTokenType.False:
                    return SignalValue.From(false);
                case JsonTokenType.Number:
                    if (reader.TryGetInt64(out var int64Value))
                    {
                        return SignalValue.From(int64Value);
                    }

                    if (
                        reader.TryGetDouble(out var doubleValue)
                        && !double.IsNaN(doubleValue)
                        && !double.IsInfinity(doubleValue)
                    )
                    {
                        return SignalValue.From(doubleValue);
                    }

                    throw new JsonException("SignalValue does not allow non-finite numbers.");
                case JsonTokenType.String:
                    return SignalValue.From(reader.GetString());
                default:
                    throw new JsonException("SignalValue supports only JSON null, boolean, number, or string values.");
            }
        }

        public override void Write(Utf8JsonWriter writer, SignalValue value, JsonSerializerOptions options) =>
            value.WriteTo(writer);
    }
}
