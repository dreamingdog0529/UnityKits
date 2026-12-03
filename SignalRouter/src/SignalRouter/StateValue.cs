using System;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    public enum StateFieldKind
    {
        Boolean,
        Int32,
        Int64,
        Double,
        String,
    }

    public readonly struct StateValue : IEquatable<StateValue>
    {
        private readonly bool _bool;
        private readonly long _integer;
        private readonly double _number;
        private readonly string? _text;

        private StateValue(StateFieldKind kind, bool boolean, long integer, double number, string? text)
        {
            Kind = kind;
            _bool = boolean;
            _integer = integer;
            _number = number;
            _text = text;
        }

        public StateFieldKind Kind { get; }

        public static StateValue FromBoolean(bool value) => new StateValue(StateFieldKind.Boolean, value, 0, 0, null);

        public static StateValue FromInt32(int value) => new StateValue(StateFieldKind.Int32, false, value, 0, null);

        public static StateValue FromInt64(long value) => new StateValue(StateFieldKind.Int64, false, value, 0, null);

        public static StateValue FromDouble(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentException("State values cannot be NaN or Infinity.", nameof(value));
            return new StateValue(StateFieldKind.Double, false, 0, value, null);
        }

        public static StateValue FromString(string value)
        {
            if (value == null)
                throw new ArgumentNullException(nameof(value));
            return new StateValue(StateFieldKind.String, false, 0, 0, value);
        }

        public bool BooleanValue => Kind == StateFieldKind.Boolean ? _bool : throw new InvalidOperationException("The value is not a Boolean.");

        public int Int32Value => Kind == StateFieldKind.Int32 ? (int)_integer : throw new InvalidOperationException("The value is not an Int32.");

        public long Int64Value
        {
            get
            {
                if (Kind == StateFieldKind.Int32 || Kind == StateFieldKind.Int64)
                    return _integer;
                throw new InvalidOperationException("The value is not an integer.");
            }
        }

        public double DoubleValue => Kind == StateFieldKind.Double ? _number : throw new InvalidOperationException("The value is not a Double.");

        public string StringValue => Kind == StateFieldKind.String ? _text! : throw new InvalidOperationException("The value is not a String.");

        internal string CanonicalText()
        {
            switch (Kind)
            {
                case StateFieldKind.Boolean:
                    return _bool ? "true" : "false";
                case StateFieldKind.Int32:
                    return ((int)_integer).ToString(CultureInfo.InvariantCulture);
                case StateFieldKind.Int64:
                    return _integer.ToString(CultureInfo.InvariantCulture);
                case StateFieldKind.Double:
                    return _number.ToString("R", CultureInfo.InvariantCulture);
                case StateFieldKind.String:
                    return _text ?? string.Empty;
                default:
                    throw new InvalidOperationException("Unknown state field kind.");
            }
        }

        public bool Equals(StateValue other)
        {
            if (Kind != other.Kind)
                return false;
            switch (Kind)
            {
                case StateFieldKind.Boolean:
                    return _bool == other._bool;
                case StateFieldKind.Int32:
                case StateFieldKind.Int64:
                    return _integer == other._integer;
                case StateFieldKind.Double:
                    return _number.Equals(other._number);
                case StateFieldKind.String:
                    return string.Equals(_text, other._text, StringComparison.Ordinal);
                default:
                    return false;
            }
        }

        public override bool Equals(object obj) => obj is StateValue other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind * 397;
                hash ^= _bool.GetHashCode();
                hash ^= _integer.GetHashCode();
                hash ^= _number.GetHashCode();
                hash ^= _text == null ? 0 : StringComparer.Ordinal.GetHashCode(_text);
                return hash;
            }
        }

        public override string ToString() => Kind + ":" + CanonicalText();

        public static bool operator ==(StateValue left, StateValue right) => left.Equals(right);

        public static bool operator !=(StateValue left, StateValue right) => !left.Equals(right);

        public static implicit operator StateValue(bool value) => FromBoolean(value);

        public static implicit operator StateValue(int value) => FromInt32(value);

        public static implicit operator StateValue(long value) => FromInt64(value);

        public static implicit operator StateValue(double value) => FromDouble(value);

        public static implicit operator StateValue(string value) => FromString(value);
    }
}
