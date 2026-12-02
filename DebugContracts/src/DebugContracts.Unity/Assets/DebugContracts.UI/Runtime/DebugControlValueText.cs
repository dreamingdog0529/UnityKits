#nullable enable
using System.Text.Json;

namespace DebugContracts.UI
{
    public static class DebugControlValueText
    {
        public static string Format(JsonElement? value)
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
    }
}
