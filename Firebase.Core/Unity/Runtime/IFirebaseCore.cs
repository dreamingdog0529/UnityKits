using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public interface IFirebaseCore
    {
        FirebaseInitState State { get; }

        bool IsReady { get; }

        FirebaseInitResult? LastResult { get; }

        FirebaseCoreStats GetStats();

        void StartBackgroundInitialization();

        ValueTask<FirebaseInitResult> EnsureInitializedAsync(CancellationToken cancellationToken = default);

        ValueTask<bool> WaitUntilReadyAsync(CancellationToken cancellationToken = default);

        IDisposable OnReady(Action callback);

        event Action<FirebaseInitState>? StateChanged;

        event Action<FirebaseInitResult>? Initialized;

        event Action<FirebaseInitResult>? InitializationFailed;

        event Action<FirebaseCoreStats>? StatsChanged;
    }
}
