using System;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Firebase.Core
{
    public sealed class DisabledFirebaseCore : IFirebaseCore
    {
        private static readonly FirebaseInitResult _disabledResult = FirebaseInitResult.Disabled();

        private DisabledFirebaseCore() { }

        public static DisabledFirebaseCore Instance { get; } = new();

        public FirebaseInitState State => FirebaseInitState.Failed;

        public bool IsReady => false;

        public FirebaseInitResult? LastResult => _disabledResult;

        public event Action<FirebaseInitState>? StateChanged
        {
            add { }
            remove { }
        }

        public event Action<FirebaseInitResult>? Initialized
        {
            add { }
            remove { }
        }

        public event Action<FirebaseInitResult>? InitializationFailed
        {
            add { }
            remove { }
        }

        public event Action<FirebaseCoreStats>? StatsChanged
        {
            add { }
            remove { }
        }

        public FirebaseCoreStats GetStats() =>
            new(
                state: FirebaseInitState.Failed,
                totalRuns: 0,
                totalDependencyCheckAttempts: 0,
                dedupHits: 0,
                cacheHits: 0,
                totalFailures: 0,
                lastResult: _disabledResult
            );

        public void StartBackgroundInitialization() { }

        public ValueTask<FirebaseInitResult> EnsureInitializedAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<FirebaseInitResult>(Task.FromCanceled<FirebaseInitResult>(cancellationToken));
            }

            return new ValueTask<FirebaseInitResult>(_disabledResult);
        }

        public ValueTask<bool> WaitUntilReadyAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask<bool>(Task.FromCanceled<bool>(cancellationToken));
            }

            return new ValueTask<bool>(false);
        }

        public IDisposable OnReady(Action callback)
        {
            if (callback is null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            return NoOpDisposable.Instance;
        }

        private sealed class NoOpDisposable : IDisposable
        {
            public static readonly NoOpDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
