using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    [JsonConverter(typeof(CamelCaseEnumJsonConverter))]
    public enum DebugControlOperation
    {
        Invoke,
        SetValue,
    }

    public readonly struct DebugControlExecution
    {
        public DebugControlExecution(
            string controlId,
            DebugControlKind? kind,
            DebugControlOperation operation,
            DebugControlResult result,
            JsonElement? value = null
        )
        {
            ControlId = controlId;
            Kind = kind;
            Operation = operation;
            Result = result;
            // 呼び出し元の JsonDocument 解放後も安全に参照できるよう独立した要素へ複製する
            Value = value is { ValueKind: not JsonValueKind.Undefined } element ? element.Clone() : null;
        }

        public string ControlId { get; }

        public DebugControlKind? Kind { get; }

        public DebugControlOperation Operation { get; }

        public DebugControlResult Result { get; }

        public JsonElement? Value { get; }

        public bool IsSuccess => Result.IsSuccess;
    }
}
