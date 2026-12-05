using System;

namespace UnityKits.Lifecycle
{
    public interface IAppLifecycle
    {
        bool IsPaused { get; }

        bool IsFocused { get; }

        bool IsQuitting { get; }

        event Action<bool>? IsPausedChanged;

        event Action<bool>? IsFocusedChanged;

        event Action? Quitting;
    }
}
