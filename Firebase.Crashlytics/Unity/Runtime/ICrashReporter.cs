using System;

namespace UnityKits.Firebase.Crashlytics
{
    public interface ICrashReporter
    {
        bool CollectionEnabled { get; set; }

        bool ReportUncaughtExceptionsAsFatal { get; set; }

        event Action<bool>? CollectionEnabledChanged;

        event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        void Log(string message);

        void RecordException(Exception exception);

        void SetCustomKey(string key, string value);

        void SetUserId(string? userId);
    }
}
