using System;

namespace UnityKits.Firebase.Crashlytics
{
    public interface ICrashReporter
    {
        bool CollectionEnabled { get; set; }

        bool ReportUncaughtExceptionsAsFatal { get; set; }

        event Action<bool>? CollectionEnabledChanged;

        event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        ICrashReporter Log(string message);

        ICrashReporter RecordException(Exception exception);

        ICrashReporter SetCustomKey(string key, string value);

        ICrashReporter SetUserId(string? userId);
    }
}
