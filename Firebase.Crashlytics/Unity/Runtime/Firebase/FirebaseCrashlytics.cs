using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public static class FirebaseCrashlytics
    {
        public static async UniTask<bool> InitializeAsync(IFirebaseCoreInitializer coreInitializer, SwitchableCrashReporter reporter, CancellationToken cancellationToken = default)
        {
            if (coreInitializer == null)
                throw new ArgumentNullException(nameof(coreInitializer));
            if (reporter == null)
                throw new ArgumentNullException(nameof(reporter));

            var initialized = await coreInitializer.EnsureInitializedAsync(cancellationToken);
            if (!initialized)
            {
                reporter.SwitchTo(NullCrashReporter.Instance);
                return false;
            }

            var firebaseReporter = new FirebaseCrashlyticsReporter();
            firebaseReporter.ReportUncaughtExceptionsAsFatal = true;
            reporter.SwitchTo(firebaseReporter);
            return true;
        }
    }
}
