using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace UnityKits.SignalRouter.Internal
{
    internal static class JsonWriter
    {
        internal static string Write(object? value)
        {
            var builder = new StringBuilder();
            WriteValue(builder, value);
            return builder.ToString();
        }

        private static void WriteValue(StringBuilder builder, object? value)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }

            if (value is string text)
            {
                WriteString(builder, text);
                return;
            }

            if (value is bool boolean)
            {
                builder.Append(boolean ? "true" : "false");
                return;
            }

            if (value is long integer)
            {
                builder.Append(integer.ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (value is int int32)
            {
                builder.Append(int32.ToString(CultureInfo.InvariantCulture));
                return;
            }

            if (value is double number)
            {
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            }

            if (value is IDictionary dictionary)
            {
                var keys = new List<string>();
                foreach (var key in dictionary.Keys)
                    keys.Add((string)key);
                keys.Sort(StringComparer.Ordinal);
                builder.Append('{');
                var first = true;
                foreach (var key in keys)
                {
                    if (!first)
                        builder.Append(',');
                    first = false;
                    WriteString(builder, key);
                    builder.Append(':');
                    WriteValue(builder, dictionary[key]);
                }

                builder.Append('}');
                return;
            }

            if (value is IEnumerable sequence)
            {
                builder.Append('[');
                var first = true;
                foreach (var item in sequence)
                {
                    if (!first)
                        builder.Append(',');
                    first = false;
                    WriteValue(builder, item);
                }

                builder.Append(']');
                return;
            }

            throw new ArgumentException("Unsupported JSON value type: " + value.GetType().FullName);
        }

        private static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            foreach (var c in value)
            {
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ')
                        {
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(c);
                        }

                        break;
                }
            }

            builder.Append('"');
        }
    }

    internal sealed class JsonParser
    {
        private readonly string _text;
        private int _position;

        private JsonParser(string text)
        {
            _text = text;
        }

        internal static object Parse(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));
            var parser = new JsonParser(text);
            parser.SkipWhitespace();
            var value = parser.ParseValue();
            parser.SkipWhitespace();
            if (parser._position != parser._text.Length)
                throw new FormatException("Trailing characters after the JSON value.");
            return value;
        }

        private object ParseValue()
        {
            SkipWhitespace();
            if (_position >= _text.Length)
                throw new FormatException("Unexpected end of JSON.");
            var c = _text[_position];
            if (c == '{')
                return ParseObject();
            if (c == '[')
                return ParseArray();
            if (c == '"')
                return ParseString();
            if (c == 't')
            {
                Expect("true");
                return true;
            }
            if (c == 'f')
            {
                Expect("false");
                return false;
            }
            if (c == 'n')
            {
                Expect("null");
                return null!;
            }
            return ParseNumber();
        }

        private Dictionary<string, object> ParseObject()
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            _position++;
            SkipWhitespace();
            if (Peek('}'))
            {
                _position++;
                return result;
            }
            while (true)
            {
                SkipWhitespace();
                var key = ParseString();
                SkipWhitespace();
                if (!Peek(':'))
                    throw new FormatException("Expected ':' in a JSON object.");
                _position++;
                result[key] = ParseValue();
                SkipWhitespace();
                if (Peek('}'))
                {
                    _position++;
                    return result;
                }
                if (!Peek(','))
                    throw new FormatException("Expected ',' in a JSON object.");
                _position++;
            }
        }

        private List<object> ParseArray()
        {
            var result = new List<object>();
            _position++;
            SkipWhitespace();
            if (Peek(']'))
            {
                _position++;
                return result;
            }
            while (true)
            {
                result.Add(ParseValue());
                SkipWhitespace();
                if (Peek(']'))
                {
                    _position++;
                    return result;
                }
                if (!Peek(','))
                    throw new FormatException("Expected ',' in a JSON array.");
                _position++;
            }
        }

        private string ParseString()
        {
            if (!Peek('"'))
                throw new FormatException("Expected a JSON string.");
            _position++;
            var builder = new StringBuilder();
            while (_position < _text.Length)
            {
                var c = _text[_position++];
                if (c == '"')
                    return builder.ToString();
                if (c == '\\')
                {
                    if (_position >= _text.Length)
                        break;
                    var escape = _text[_position++];
                    switch (escape)
                    {
                        case '"':
                            builder.Append('"');
                            break;
                        case '\\':
                            builder.Append('\\');
                            break;
                        case '/':
                            builder.Append('/');
                            break;
                        case 'b':
                            builder.Append('\b');
                            break;
                        case 'f':
                            builder.Append('\f');
                            break;
                        case 'n':
                            builder.Append('\n');
                            break;
                        case 'r':
                            builder.Append('\r');
                            break;
                        case 't':
                            builder.Append('\t');
                            break;
                        case 'u':
                            if (_position + 4 > _text.Length)
                                throw new FormatException("Invalid unicode escape.");
                            builder.Append((char)int.Parse(_text.AsSpan(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                            _position += 4;
                            break;
                        default:
                            throw new FormatException("Invalid escape in a JSON string.");
                    }
                }
                else
                {
                    builder.Append(c);
                }
            }

            throw new FormatException("Unterminated JSON string.");
        }

        private object ParseNumber()
        {
            var start = _position;
            var isDouble = false;
            while (_position < _text.Length)
            {
                var c = _text[_position];
                if (c == '.' || c == 'e' || c == 'E')
                    isDouble = true;
                if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    _position++;
                else
                    break;
            }

            if (start == _position)
                throw new FormatException("Invalid JSON value.");
            var text = _text.Substring(start, _position - start);
            if (!isDouble && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
                return integer;
            return double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private void Expect(string literal)
        {
            if (_position + literal.Length > _text.Length || string.CompareOrdinal(_text, _position, literal, 0, literal.Length) != 0)
            {
                throw new FormatException("Invalid JSON literal.");
            }

            _position += literal.Length;
        }

        private bool Peek(char c) => _position < _text.Length && _text[_position] == c;

        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
                _position++;
        }
    }

    internal static class StateValueJson
    {
        internal static Dictionary<string, object> Encode(StateValue value)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal) { ["kind"] = value.Kind.ToString() };
            switch (value.Kind)
            {
                case StateFieldKind.Boolean:
                    result["value"] = value.BooleanValue;
                    break;
                case StateFieldKind.Int32:
                    result["value"] = (long)value.Int32Value;
                    break;
                case StateFieldKind.Int64:
                    result["value"] = value.Int64Value;
                    break;
                case StateFieldKind.Double:
                    result["value"] = value.DoubleValue;
                    break;
                case StateFieldKind.String:
                    result["value"] = value.StringValue;
                    break;
            }

            return result;
        }

        internal static StateValue Decode(object node)
        {
            var map = RequireMap(node);
            var kind = Enum.Parse<StateFieldKind>(RequireString(map, "kind"));
            var raw = map["value"];
            switch (kind)
            {
                case StateFieldKind.Boolean:
                    return StateValue.FromBoolean((bool)raw);
                case StateFieldKind.Int32:
                    return StateValue.FromInt32(checked((int)ToLong(raw)));
                case StateFieldKind.Int64:
                    return StateValue.FromInt64(ToLong(raw));
                case StateFieldKind.Double:
                    return StateValue.FromDouble(raw is long integer ? integer : (double)raw);
                case StateFieldKind.String:
                    return StateValue.FromString((string)raw);
                default:
                    throw new FormatException("Unknown state field kind.");
            }
        }

        internal static Dictionary<string, object> EncodeValues(IReadOnlyDictionary<string, StateValue> values)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (values != null)
            {
                foreach (var pair in values)
                    result[pair.Key] = Encode(pair.Value);
            }

            return result;
        }

        internal static IReadOnlyDictionary<string, StateValue> DecodeValues(object? node)
        {
            var result = new Dictionary<string, StateValue>(StringComparer.Ordinal);
            if (node == null)
                return result;
            var map = RequireMap(node);
            foreach (var pair in map)
                result[pair.Key] = Decode(pair.Value);
            return result;
        }

        internal static long ToLong(object raw)
        {
            if (raw is long integer)
                return integer;
            if (raw is double number)
                return checked((long)number);
            throw new FormatException("Expected a JSON number.");
        }

        internal static Dictionary<string, object> RequireMap(object node)
        {
            if (node is Dictionary<string, object> map)
                return map;
            throw new FormatException("Expected a JSON object.");
        }

        internal static string RequireString(Dictionary<string, object> map, string key)
        {
            if (map.TryGetValue(key, out var value) && value is string text)
                return text;
            throw new FormatException("Missing string field '" + key + "'.");
        }

        internal static string? OptionalString(Dictionary<string, object> map, string key) => map.TryGetValue(key, out var value) ? value as string : null;
    }
}
