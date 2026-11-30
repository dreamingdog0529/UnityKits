using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using SignalRouter.Contracts;

namespace SignalRouter.Adapter.Unity
{
    public static class FieldValueJson
    {
        public static FieldValue FromJson(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.String:
                    return FieldValue.Of(element.GetString());
                case JsonValueKind.Number:
                    if (element.TryGetInt64(out var integer))
                    {
                        return FieldValue.Of(integer);
                    }

                    var number = element.GetDouble();
                    if (double.IsInfinity(number))
                    {
                        throw new ArgumentException(
                            "A JSON number outside the finite double range has no field value.",
                            nameof(element)
                        );
                    }

                    return FieldValue.Of(number);
                case JsonValueKind.True:
                    return FieldValue.Of(true);
                case JsonValueKind.False:
                    return FieldValue.Of(false);
                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return FieldValue.Null;
                default:
                    return FieldValue.Of(ToCanonicalJson(element));
            }
        }

        public static string ToCanonicalJson(JsonElement element)
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                WriteCanonical(writer, element);
                writer.Flush();
            }

            return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
        }

        public static string ToJsonText(FieldValue value)
        {
            if (value.IsDefault)
            {
                throw new ArgumentException(
                    "A default field value has no JSON form.",
                    nameof(value)
                );
            }

            switch (value.Kind)
            {
                case FieldValueKind.String:
                    return JsonSerializer.Serialize(value.AsString);
                case FieldValueKind.Integer:
                    return value.AsInteger.ToString(CultureInfo.InvariantCulture);
                case FieldValueKind.Boolean:
                    return value.AsBoolean ? "true" : "false";
                case FieldValueKind.Float:
                    var number = value.AsFloat;
                    if (double.IsInfinity(number))
                    {
                        throw new ArgumentException(
                            "An infinite field value has no JSON form.",
                            nameof(value)
                        );
                    }

                    return number.ToString("R", CultureInfo.InvariantCulture);
                case FieldValueKind.Null:
                    return "null";
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        "Unknown field value kind."
                    );
            }
        }

        public static JsonElement ToJson(FieldValue value)
        {
            using (var document = JsonDocument.Parse(ToJsonText(value)))
            {
                return document.RootElement.Clone();
            }
        }

        private static void WriteCanonical(Utf8JsonWriter writer, JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var properties = new List<JsonProperty>();
                    foreach (var property in element.EnumerateObject())
                    {
                        properties.Add(property);
                    }

                    properties.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
                    writer.WriteStartObject();
                    foreach (var property in properties)
                    {
                        writer.WritePropertyName(property.Name);
                        WriteCanonical(writer, property.Value);
                    }

                    writer.WriteEndObject();
                    break;
                case JsonValueKind.Array:
                    writer.WriteStartArray();
                    foreach (var item in element.EnumerateArray())
                    {
                        WriteCanonical(writer, item);
                    }

                    writer.WriteEndArray();
                    break;
                case JsonValueKind.String:
                    writer.WriteStringValue(element.GetString());
                    break;
                case JsonValueKind.Number:
                    if (element.TryGetInt64(out var integer))
                    {
                        writer.WriteNumberValue(integer);
                    }
                    else
                    {
                        writer.WriteNumberValue(element.GetDouble());
                    }

                    break;
                case JsonValueKind.True:
                    writer.WriteBooleanValue(true);
                    break;
                case JsonValueKind.False:
                    writer.WriteBooleanValue(false);
                    break;
                default:
                    writer.WriteNullValue();
                    break;
            }
        }
    }
}
