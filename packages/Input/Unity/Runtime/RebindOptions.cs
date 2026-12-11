using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed record RebindOptions
    {
        public const string DefaultCancelControlPath = "<Keyboard>/escape";

        private const string PointerPositionControlPath = "<Pointer>/position";
        private const string PointerDeltaControlPath = "<Pointer>/delta";
        private const string MouseScrollControlPath = "<Mouse>/scroll";
        private const string MouseScrollXControlPath = "<Mouse>/scroll/x";
        private const string MouseScrollYControlPath = "<Mouse>/scroll/y";

        public static IReadOnlyList<string> DefaultExcludedControls { get; } =
            Array.AsReadOnly(new[] { PointerPositionControlPath, PointerDeltaControlPath, MouseScrollControlPath });

        public static RebindOptions Default { get; } = new();

        public string? CancelControlPath { get; init; } = DefaultCancelControlPath;

        public IReadOnlyList<string> ExcludedControls { get; init; } = DefaultExcludedControls;

        public bool SuppressInput { get; init; } = true;

        public RebindConflictScope ConflictScope { get; init; } = RebindConflictScope.SameActionMap;

        public RebindConflictResolution ConflictResolution { get; init; } = RebindConflictResolution.Reject;

        public bool PreferScrollWheelDirections { get; init; }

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

        public RebindOptions WithConflictScope(RebindConflictScope conflictScope)
        {
            if (conflictScope is not (RebindConflictScope.SameActionMap or RebindConflictScope.EntireAsset))
                throw new ArgumentOutOfRangeException(
                    nameof(conflictScope),
                    conflictScope,
                    "未定義の競合走査範囲が指定されました。"
                );

            return this with
            {
                ConflictScope = conflictScope,
            };
        }

        public RebindOptions WithConflictResolution(RebindConflictResolution conflictResolution)
        {
            if (
                conflictResolution
                is not (
                    RebindConflictResolution.Reject
                    or RebindConflictResolution.Swap
                    or RebindConflictResolution.Overwrite
                    or RebindConflictResolution.Allow
                )
            )
                throw new ArgumentOutOfRangeException(
                    nameof(conflictResolution),
                    conflictResolution,
                    "未定義の競合解決方針が指定されました。"
                );

            return this with
            {
                ConflictResolution = conflictResolution,
            };
        }

        public RebindOptions AllowScrollWheelDirections()
        {
            var current = ExcludedControls ?? Array.Empty<string>();
            var next = new List<string>(current.Count + 2);
            var hasScrollX = false;
            var hasScrollY = false;

            for (var i = 0; i < current.Count; i++)
            {
                var path = current[i];
                if (string.Equals(path, MouseScrollControlPath, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (string.Equals(path, MouseScrollXControlPath, StringComparison.OrdinalIgnoreCase))
                    hasScrollX = true;
                else if (string.Equals(path, MouseScrollYControlPath, StringComparison.OrdinalIgnoreCase))
                    hasScrollY = true;

                next.Add(path);
            }

            // 軸そのものではなく up/down/left/right の方向コントロールを拾わせるため x/y を除外する
            if (!hasScrollX)
                next.Add(MouseScrollXControlPath);
            if (!hasScrollY)
                next.Add(MouseScrollYControlPath);

            return this with
            {
                ExcludedControls = Array.AsReadOnly(next.ToArray()),
                PreferScrollWheelDirections = true,
            };
        }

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
