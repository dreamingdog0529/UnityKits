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

        public FirebaseCrashlyticsEntryPoint(CrashlyticsCoordinator coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        }

        public void Start()
        {
            _coordinator.StartInBackground(_cts.Token);
        }

        public void Dispose()
        {
            _cts.Cancel();
            _cts.Dispose();
        }
    }
}
#endif
