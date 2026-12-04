using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace UnityKits.Input
{
    public sealed record RebindOptions
    {
        public static IReadOnlyList<string> DefaultExcludedControls { get; } = Array.AsReadOnly(new[] { "<Pointer>/position", "<Pointer>/delta", "<Mouse>/scroll" });

        public static RebindOptions Default { get; } = new();

        public string? CancelControlPath { get; init; } = "<Keyboard>/escape";

        public IReadOnlyList<string> ExcludedControls { get; init; } = DefaultExcludedControls;

        public bool SuppressInput { get; init; } = true;

        public Action<InputActionRebindingExtensions.RebindingOperation>? ConfigureOperation { get; init; }
    }
}
