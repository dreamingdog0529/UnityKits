using System;
using UnityKits.Firebase.Core;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public static class FirebaseCrashlytics
    {
        public static CrashlyticsBuilder CreateBuilder(
            IFirebaseCoreInitializer coreInitializer,
            bool reportUncaughtExceptionsAsFatal = true
        )
        {
            if (coreInitializer is null)
                throw new ArgumentNullException(nameof(coreInitializer));

            var backend = new FirebaseCrashlyticsBackend(coreInitializer, reportUncaughtExceptionsAsFatal);
            return CrashlyticsBuilder.Create(backend);
        }

        public static CrashlyticsCoordinator CreateCoordinator(
            IFirebaseCoreInitializer coreInitializer,
            int bufferCapacity = BufferedCrashReporter.DefaultBufferCapacity,
            bool reportUncaughtExceptionsAsFatal = true
        )
        {
            return CreateBuilder(coreInitializer, reportUncaughtExceptionsAsFatal)
                .WithBufferCapacity(bufferCapacity)
                .Build();
        }
    }
}
