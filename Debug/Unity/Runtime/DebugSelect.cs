using System;
using System.Collections.Generic;
using System.Text.Json;

namespace UnityKits.Debug
{
    public sealed class DebugSelect : DebugValueControl<string>
    {
        public DebugSelect(
            string id,
            IReadOnlyList<string> options,
            Func<string> getter,
            Action<string> setter,
            string? label = null,
            Func<bool>? isInteractable = null
        )
            : base(id, DebugControlKind.Select, getter, setter, label, isInteractable)
        {
            if (options is null)
                throw new ArgumentNullException(nameof(options));
            if (options.Count == 0)
                throw new ArgumentException("Options must not be empty.", nameof(options));

            // 呼び出し側のリスト変更が候補検証へ波及しないよう複製する
            var copy = new string[options.Count];
            for (var i = 0; i < options.Count; i++)
            {
                copy[i] = options[i] ?? throw new ArgumentException("Options must not contain null.", nameof(options));
            }

            Options = Array.AsReadOnly(copy);
        }

        public IReadOnlyList<string> Options { get; }

        public override DebugControlSnapshot CaptureSnapshot()
        {
            TryCaptureState(out var isInteractable, out var value, out var error);
            return new DebugControlSnapshot(
                Id,
                Label,
                Kind,
                isInteractable,
                canInvoke: false,
                canSetValue: true,
                value: value,
                options: Options,
                error: error
            );
        }

        protected override bool TryReadValue(JsonElement element, out string value, out string? error)
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                value = string.Empty;
                error = "Value must be a string.";
                return false;
            }

            value = element.GetString()!;
            error = null;
            return true;
        }

        protected override DebugControlResult Validate(ref string value)
        {
            if (value is null || !Contains(Options, value))
            {
                return DebugControlResult.Fail(
                    DebugControlError.InvalidValue,
                    $"Value must be one of the options: {value}"
                );
            }

            return DebugControlResult.Ok;
        }

        private static bool Contains(IReadOnlyList<string> options, string value)
        {
            for (var i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i], value, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}
