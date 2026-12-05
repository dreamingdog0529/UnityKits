using System;

namespace UnityKits.Firebase.Crashlytics
{
    public readonly struct CrashlyticsInitializationResult
    {
        public CrashlyticsInitializationResult(bool isInitialized, ICrashReporter reporter)
        {
            IsInitialized = isInitialized;
            Reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
        }

        public bool IsInitialized { get; }

        public ICrashReporter Reporter { get; }
    }
}
