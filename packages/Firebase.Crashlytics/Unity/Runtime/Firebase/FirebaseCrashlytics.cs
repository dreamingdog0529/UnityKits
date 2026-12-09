using System;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public static class FirebaseCrashlytics
    {
        public static CrashlyticsBuilder CreateBuilder(
            IFirebaseCore firebaseCore,
            bool reportUncaughtExceptionsAsFatal = true
        )
        {
            if (firebaseCore is null)
            {
                throw new ArgumentNullException(nameof(firebaseCore));
            }

            var backend = new FirebaseCrashlyticsBackend(firebaseCore, reportUncaughtExceptionsAsFatal);
            return CrashlyticsBuilder.Create(backend);
        }

        public static CrashlyticsCoordinator CreateCoordinator(
            IFirebaseCore firebaseCore,
            int bufferCapacity = BufferedCrashReporter.DefaultBufferCapacity,
            bool reportUncaughtExceptionsAsFatal = true
        )
        {
            return CreateBuilder(firebaseCore, reportUncaughtExceptionsAsFatal)
                .WithBufferCapacity(bufferCapacity)
                .Build();
        }
    }
}
