using System.Text.Encodings.Web;
using System.Text.Json;

namespace UnityKits.Debug.UI
{
    internal static class DebugPanelFormatter
    {
        // パネルは人が読む面のため、日本語をエスケープせずそのまま出す
        private static readonly JsonSerializerOptions _indentedOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        public static string FormatSection(DebugSectionSnapshot section)
        {
            if (section.IsError)
            {
                return JsonSerializer.Serialize(
                    new SectionErrorPayload(section.Error ?? string.Empty),
                    _indentedOptions
                );
            }

            if (section.Data is not { } data || data.ValueKind == JsonValueKind.Undefined)
            {
                return string.Empty;
            }

            return JsonSerializer.Serialize(data, _indentedOptions);
        }

        public static string FormatControlValue(JsonElement? value)
        {
            if (value is null)
                return string.Empty;

            var element = value.Value;
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString() ?? string.Empty,
                JsonValueKind.Null => string.Empty,
                JsonValueKind.Undefined => string.Empty,
                _ => element.GetRawText(),
            };
        }

        public static string FormatRawJson(JsonElement? value)
        {
            if (value is not { } element || element.ValueKind == JsonValueKind.Undefined)
                return string.Empty;

            return element.GetRawText();
        }

        private sealed class SectionErrorPayload
        {
            public SectionErrorPayload(string error)
            {
                Error = error;
            }

            public string Error { get; }
        }
    }
}
