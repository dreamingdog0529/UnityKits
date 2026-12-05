using System;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class NullCrashReporter : ICrashReporter
    {
        public static NullCrashReporter Instance { get; } = new();

        public bool CollectionEnabled
        {
            get => false;
            set { }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get => false;
            set { }
        }

        public void Log(string message)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));
        }

        public void RecordException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));
        }

        public void SetCustomKey(string key, string value)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));
        }

        public void SetUserId(string? userId) { }
    }
}
