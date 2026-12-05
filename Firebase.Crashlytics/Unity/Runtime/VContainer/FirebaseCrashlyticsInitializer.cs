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
        private readonly IFirebaseCoreInitializer _coreInitializer;
        private readonly SwitchableCrashReporter _reporter;

        public FirebaseCrashlyticsInitializer(IFirebaseCoreInitializer coreInitializer, SwitchableCrashReporter reporter)
        {
            _coreInitializer = coreInitializer;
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
                await FirebaseCrashlytics.InitializeAsync(_coreInitializer, _reporter, cancellationToken);
            }
            catch (OperationCanceledException) { }
        }
    }
}
#endif
