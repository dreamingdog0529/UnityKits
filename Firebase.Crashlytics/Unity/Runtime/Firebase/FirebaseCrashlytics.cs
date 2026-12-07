using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public static class FirebaseCrashlytics
    {
        public static UniTask<bool> InitializeAsync(
            IFirebaseCore firebaseCore,
            SwitchableCrashReporter reporter,
            CancellationToken cancellationToken = default
        )
        {
            if (firebaseCore is null)
            {
                throw new ArgumentNullException(nameof(firebaseCore));
            }

            if (reporter is null)
            {
                throw new ArgumentNullException(nameof(reporter));
            }

            return InitializeAsyncCore(firebaseCore, reporter, cancellationToken);
        }

        private static async UniTask<bool> InitializeAsyncCore(
            IFirebaseCore firebaseCore,
            SwitchableCrashReporter reporter,
            CancellationToken cancellationToken
        )
        {
            var initialized = await firebaseCore.WaitUntilReadyAsync(cancellationToken);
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
