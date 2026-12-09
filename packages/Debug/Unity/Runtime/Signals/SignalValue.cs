using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug.Signals
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum SignalValueKind
    {
        None = 0,
        Bool = 1,
        Number = 2,
        String = 3,
    }

    public readonly struct SignalValue : IEquatable<SignalValue>
    {
        private readonly bool _boolValue;
        private readonly double _numberValue;
        private readonly string? _stringValue;

        private SignalValue(SignalValueKind kind, bool boolValue, double numberValue, string? stringValue)
        {
            Kind = kind;
            _boolValue = boolValue;
            _numberValue = numberValue;
            _stringValue = stringValue;
        }

        public static SignalValue None => default;

        public SignalValueKind Kind { get; }

        public bool IsNone => Kind == SignalValueKind.None;

        public static SignalValue From(bool value) => FromBool(value);

        public static SignalValue From(double value) => FromNumber(value);

        public static SignalValue From(int value) => FromInt(value);

        public static SignalValue From(string? value) => FromString(value);

        public static SignalValue FromBool(bool value) => new(SignalValueKind.Bool, value, 0d, null);

        public static SignalValue FromNumber(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Value must be a finite number.");
            }

            // Normalize -0.0 to 0.0 so equality and hashing are deterministic.
            var normalized = value == 0d ? 0d : value;
            return new(SignalValueKind.Number, false, normalized, null);
        }

        public static SignalValue FromInt(int value) => FromNumber(value);

        public static SignalValue FromString(string? value) =>
            value is null ? None : new(SignalValueKind.String, false, 0d, value);

        public static SignalValue FromJsonElement(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Undefined or JsonValueKind.Null => None,
                JsonValueKind.True => FromBool(true),
                JsonValueKind.False => FromBool(false),
                JsonValueKind.Number => FromNumber(element.GetDouble()),
                JsonValueKind.String => FromString(element.GetString()),
                _ => throw new ArgumentException(
                    $"JSON value kind '{element.ValueKind}' cannot be converted to a scalar SignalValue.",
                    nameof(element)
                ),
            };
        }

        public static bool TryFromJsonElement(JsonElement element, out SignalValue value)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Undefined:
                case JsonValueKind.Null:
                    value = None;
                    return true;
                case JsonValueKind.True:
                    value = FromBool(true);
                    return true;
                case JsonValueKind.False:
                    value = FromBool(false);
                    return true;
                case JsonValueKind.Number:
                    if (element.TryGetDouble(out var number) && !double.IsNaN(number) && !double.IsInfinity(number))
                    {
                        value = FromNumber(number);
                        return true;
                    }

                    value = None;
                    return false;
                case JsonValueKind.String:
                    value = FromString(element.GetString());
                    return true;
                default:
                    value = None;
                    return false;
            }
        }

        public bool TryGetBool(out bool value)
        {
            if (Kind == SignalValueKind.Bool)
            {
                value = _boolValue;
                return true;
            }

            value = false;
            return false;
        }

        public bool TryGetNumber(out double value)
        {
            if (Kind == SignalValueKind.Number)
            {
                value = _numberValue;
                return true;
            }

            value = 0d;
            return false;
        }

        public bool TryGetInt(out int value)
        {
            if (
                Kind == SignalValueKind.Number
                && _numberValue >= int.MinValue
                && _numberValue <= int.MaxValue
                && Math.Truncate(_numberValue) == _numberValue
            )
            {
                value = (int)_numberValue;
                return true;
            }

            value = 0;
            return false;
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

        public JsonElement ToJsonElement()
        {
            return Kind switch
            {
                SignalValueKind.Bool => JsonSerializer.SerializeToElement(_boolValue),
                SignalValueKind.Number => JsonSerializer.SerializeToElement(_numberValue),
                SignalValueKind.String => JsonSerializer.SerializeToElement(_stringValue),
                _ => JsonSerializer.SerializeToElement<object?>(null),
            };
        }

        public string ToDisplayString()
        {
            return Kind switch
            {
                SignalValueKind.Bool => _boolValue ? "true" : "false",
                SignalValueKind.Number => _numberValue.ToString("G", CultureInfo.InvariantCulture),
                SignalValueKind.String => _stringValue ?? string.Empty,
                _ => string.Empty,
            };
        }

        public bool Equals(SignalValue other)
        {
            if (Kind != other.Kind)
            {
                return false;
            }

            return Kind switch
            {
                SignalValueKind.None => true,
                SignalValueKind.Bool => _boolValue == other._boolValue,
                SignalValueKind.Number => _numberValue.Equals(other._numberValue),
                SignalValueKind.String => string.Equals(_stringValue, other._stringValue, StringComparison.Ordinal),
                _ => false,
            };
        }

        public override bool Equals(object? obj) => obj is SignalValue other && Equals(other);

        public override int GetHashCode()
        {
            return Kind switch
            {
                SignalValueKind.None => 0,
                SignalValueKind.Bool => HashCode.Combine(Kind, _boolValue),
                SignalValueKind.Number => HashCode.Combine(Kind, _numberValue),
                SignalValueKind.String => HashCode.Combine(
                    Kind,
                    StringComparer.Ordinal.GetHashCode(_stringValue ?? string.Empty)
                ),
                _ => 0,
            };
        }

        public override string ToString() => Kind == SignalValueKind.None ? "null" : ToDisplayString();

        public static bool operator ==(SignalValue left, SignalValue right) => left.Equals(right);

        public static bool operator !=(SignalValue left, SignalValue right) => !left.Equals(right);
    }
}
