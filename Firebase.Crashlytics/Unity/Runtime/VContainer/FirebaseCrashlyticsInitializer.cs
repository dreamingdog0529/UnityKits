#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Crashlytics.Firebase;
using VContainer.Unity;

namespace UnityKits.Firebase.Crashlytics.VContainer
{
    internal sealed class FirebaseCrashlyticsInitializer : IAsyncStartable
    {
        private readonly IFirebaseCore _firebaseCore;
        private readonly SwitchableCrashReporter _reporter;

        public FirebaseCrashlyticsInitializer(IFirebaseCore firebaseCore, SwitchableCrashReporter reporter)
        {
            _firebaseCore = firebaseCore;
            _reporter = reporter;
        }

        public UniTask StartAsync(CancellationToken cancellationToken = default)
        {
            InitializeInBackground(cancellationToken).Forget();
            return UniTask.CompletedTask;
        }

        private async UniTaskVoid InitializeInBackground(CancellationToken cancellationToken)
        {
            try
            {
                await FirebaseCrashlytics.InitializeAsync(_firebaseCore, _reporter, cancellationToken);
            }
            catch (OperationCanceledException) { }
        }
    }
}
#endif
