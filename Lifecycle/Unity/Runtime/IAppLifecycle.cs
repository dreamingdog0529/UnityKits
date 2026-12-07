using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Lifecycle
{
    public interface IAppLifecycle
    {
        bool IsPaused { get; }

        bool IsFocused { get; }

        bool IsQuitting { get; }

        bool IsActive { get; }

        CancellationToken QuittingToken { get; }

        event Action<bool>? IsPausedChanged;

        event Action<bool>? IsFocusedChanged;

        event Action? LowMemory;

        event Action? Quitting;

        Task WaitForQuitAsync(CancellationToken cancellationToken = default);
    }
}
