using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed record RebindOptions
    {
        public const string DefaultCancelControlPath = "<Keyboard>/escape";

        public static IReadOnlyList<string> DefaultExcludedControls { get; } =
            Array.AsReadOnly(new[] { "<Pointer>/position", "<Pointer>/delta", "<Mouse>/scroll" });

        public static RebindOptions Default { get; } = new();

        public string? CancelControlPath { get; init; } = DefaultCancelControlPath;

        public IReadOnlyList<string> ExcludedControls { get; init; } = DefaultExcludedControls;

        public bool SuppressInput { get; init; } = true;

        public Action<InputActionRebindingExtensions.RebindingOperation>? ConfigureOperation { get; init; }

        public RebindOptions WithCancelControl(string? controlPath) => this with { CancelControlPath = controlPath };

        public RebindOptions WithoutCancelControl() => this with { CancelControlPath = null };

        public RebindOptions WithExcludedControl(string controlPath)
        {
            if (string.IsNullOrWhiteSpace(controlPath))
                throw new ArgumentException("除外コントロールパスが空または空白のみです。", nameof(controlPath));

            var current = ExcludedControls ?? Array.Empty<string>();
            var next = new string[current.Count + 1];
            for (var i = 0; i < current.Count; i++)
            {
                next[i] = current[i];
            }

            next[current.Count] = controlPath;
            return this with { ExcludedControls = Array.AsReadOnly(next) };
        }

        public RebindOptions WithExcludedControls(IReadOnlyList<string> excludedControls)
        {
            if (excludedControls is null)
                throw new ArgumentNullException(nameof(excludedControls));

            if (excludedControls.Count == 0)
                return this with { ExcludedControls = Array.Empty<string>() };

            var copy = new string[excludedControls.Count];
            for (var i = 0; i < excludedControls.Count; i++)
            {
                var controlPath = excludedControls[i];
                if (string.IsNullOrWhiteSpace(controlPath))
                    throw new ArgumentException(
                        "除外コントロールパスに空または空白のみの要素を含めることはできません。",
                        nameof(excludedControls)
                    );

                copy[i] = controlPath;
            }

            return this with
            {
                ExcludedControls = Array.AsReadOnly(copy),
            };
        }

        public RebindOptions WithSuppressInput(bool suppressInput) => this with { SuppressInput = suppressInput };

        public RebindOptions WithConfigureOperation(
            Action<InputActionRebindingExtensions.RebindingOperation>? configureOperation
        ) =>
            this with
            {
                ConfigureOperation = ConfigureOperation is null
                    ? configureOperation
                    : ConfigureOperation + configureOperation,
            };
    }
}
