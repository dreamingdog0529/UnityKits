using System.Text.Encodings.Web;
using System.Text.Json;
using UnityKits.Debug.Signals;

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

        public static string FormatSection(SignalSectionSnapshot section)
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

        public static string FormatNodeValue(SignalValue value) => value.ToDisplayString();

        public static string FormatRawJson(SignalValue value) =>
            value.IsNone ? string.Empty : value.ToJsonElement().GetRawText();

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
