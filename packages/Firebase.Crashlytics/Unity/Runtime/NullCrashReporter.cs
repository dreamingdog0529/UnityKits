using System;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class NullCrashReporter : ICrashReporter
    {
        private NullCrashReporter() { }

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

        public event Action<bool>? CollectionEnabledChanged
        {
            add { }
            remove { }
        }

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged
        {
            add { }
            remove { }
        }

        public void Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));
        }

        public void RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));
        }

        public void SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));
        }

        public void SetUserId(string? userId) { }
    }
}
