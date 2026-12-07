using System;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public sealed class FirebaseCrashlyticsBackend : ICrashlyticsBackend
    {
        private readonly IFirebaseCoreInitializer _coreInitializer;
        private readonly bool _reportUncaughtExceptionsAsFatal;

        public FirebaseCrashlyticsBackend(
            IFirebaseCoreInitializer coreInitializer,
            bool reportUncaughtExceptionsAsFatal = true
        )
        {
            _coreInitializer = coreInitializer ?? throw new ArgumentNullException(nameof(coreInitializer));
            _reportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;
        }

        public async ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
        {
            var initialized = await _coreInitializer.EnsureInitializedAsync(cancellationToken);
            if (!initialized)
                return null;

            var reporter = new FirebaseCrashlyticsReporter
            {
                ReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal,
            };
            return reporter;
        }
    }
}
