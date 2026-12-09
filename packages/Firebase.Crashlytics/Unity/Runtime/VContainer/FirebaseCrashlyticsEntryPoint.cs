#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
using System;
using System.Threading;
using VContainer.Unity;

namespace UnityKits.Firebase.Crashlytics.VContainer
{
    internal sealed class FirebaseCrashlyticsEntryPoint : IStartable, IDisposable
    {
        private readonly CrashlyticsCoordinator _coordinator;
        private readonly CancellationTokenSource _cts = new();
        private int _disposed;

        public FirebaseCrashlyticsEntryPoint(CrashlyticsCoordinator coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        }

        public void Start()
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            _coordinator.StartInBackground(_cts.Token);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cts.Cancel();
            _cts.Dispose();
        }
    }
}
#endif
