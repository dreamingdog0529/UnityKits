using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityKits.Debug
{
    public sealed class DebugControlSnapshot
    {
        public DebugControlSnapshot(
            string id,
            string label,
            DebugControlKind kind,
            bool isInteractable,
            bool canInvoke,
            bool canSetValue,
            JsonElement? value = null,
            DebugRange? range = null,
            IReadOnlyList<string>? options = null,
            string? error = null
        )
        {
            if (id is null)
                throw new ArgumentNullException(nameof(id));
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Control id must not be empty or whitespace.", nameof(id));
            if (label is null)
                throw new ArgumentNullException(nameof(label));

            Id = id;
            Label = label;
            Kind = kind;
            IsInteractable = isInteractable;
            CanInvoke = canInvoke;
            CanSetValue = canSetValue;
            Value = value is { ValueKind: not JsonValueKind.Undefined } element ? element.Clone() : null;
            Range = range;
            Error = error;

            if (options is not null)
            {
                // 呼び出し側のコレクション変更がスナップショットへ波及しないよう複製する
                var copy = new string[options.Count];
                for (var i = 0; i < options.Count; i++)
                {
                    copy[i] = options[i];
                }

                Options = Array.AsReadOnly(copy);
            }
        }

        public string Id { get; }

        public string Label { get; }

        public DebugControlKind Kind { get; }

        public bool IsInteractable { get; }

        public bool CanInvoke { get; }

        public bool CanSetValue { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Value { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public DebugRange? Range { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<string>? Options { get; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Error { get; }

        [JsonIgnore]
        public bool IsError => Error is not null;
    }
}
