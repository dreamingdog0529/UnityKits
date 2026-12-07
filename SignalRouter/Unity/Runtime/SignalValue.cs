using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.SignalRouter
{
    public enum SignalValueKind
    {
        Null = 0,
        Boolean = 1,
        Int64 = 2,
        Double = 3,
        String = 4,
    }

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

        public static SignalValue Null => default;

        public SignalValueKind Kind { get; }

        public bool IsNull => Kind == SignalValueKind.Null;

        public static SignalValue From(bool value) => new SignalValue(SignalValueKind.Boolean, boolValue: value);

        public static SignalValue From(int value) => new SignalValue(SignalValueKind.Int64, int64Value: value);

        public static SignalValue From(long value) => new SignalValue(SignalValueKind.Int64, int64Value: value);

        public static SignalValue From(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), "SignalValue does not allow NaN or Infinity.");
            }

            return new SignalValue(SignalValueKind.Double, doubleValue: value == 0.0 ? 0.0 : value);
        }

        public static SignalValue From(string? value) =>
            value is null ? Null : new SignalValue(SignalValueKind.String, stringValue: value);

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

        public bool GetBoolean() =>
            TryGetBoolean(out var value) ? value : throw new InvalidOperationException("Value is not a Boolean.");

        public long GetInt64() =>
            TryGetInt64(out var value) ? value : throw new InvalidOperationException("Value is not an Int64.");

        public double GetDouble() =>
            TryGetDouble(out var value) ? value : throw new InvalidOperationException("Value is not a number.");

        public string GetString() =>
            TryGetString(out var value) ? value : throw new InvalidOperationException("Value is not a String.");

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

                    return From(element.GetDouble());
                case JsonValueKind.String:
                    return From(element.GetString());
                default:
                    throw new FormatException(
                        "SignalValue supports only JSON null, boolean, number, or string values."
                    );
            }
        }

        public static SignalValue Parse(string text)
        {
            if (text is null)
            {
                throw new ArgumentNullException(nameof(text));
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
        }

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

        public override bool Equals(object? obj) => obj is SignalValue other && Equals(other);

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

        public static bool operator ==(SignalValue left, SignalValue right) => left.Equals(right);

        public static bool operator !=(SignalValue left, SignalValue right) => !left.Equals(right);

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
    }

    internal sealed class SignalValueJsonConverter : JsonConverter<SignalValue>
    {
        public override SignalValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return SignalValue.FromJson(document.RootElement);
        }

        public override void Write(Utf8JsonWriter writer, SignalValue value, JsonSerializerOptions options) =>
            value.WriteTo(writer);
    }
}
