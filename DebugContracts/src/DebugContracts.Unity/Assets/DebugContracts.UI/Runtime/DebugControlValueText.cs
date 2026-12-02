#nullable enable
using System.Text.Json;

namespace DebugContracts.UI
{
    /// <summary>操作要素の現在値をパネル表示用の文字列へ写す</summary>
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
