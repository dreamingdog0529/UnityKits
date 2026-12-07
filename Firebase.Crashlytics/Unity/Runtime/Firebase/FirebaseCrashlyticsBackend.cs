using System;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public sealed class FirebaseCrashlyticsBackend : ICrashlyticsBackend
    {
        private readonly IFirebaseCore _firebaseCore;
        private readonly bool _reportUncaughtExceptionsAsFatal;

        public FirebaseCrashlyticsBackend(IFirebaseCore firebaseCore, bool reportUncaughtExceptionsAsFatal = true)
        {
            _firebaseCore = firebaseCore ?? throw new ArgumentNullException(nameof(firebaseCore));
            _reportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;
        }

        public async ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
        {
            var initialized = await _firebaseCore.WaitUntilReadyAsync(cancellationToken);
            if (!initialized)
            {
                return null;
            }

            var reporter = new FirebaseCrashlyticsReporter
            {
                ReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal,
            };
            return reporter;
        }
    }
}
