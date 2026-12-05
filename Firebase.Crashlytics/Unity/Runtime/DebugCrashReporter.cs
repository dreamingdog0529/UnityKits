using System;
using UnityEngine;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class DebugCrashReporter : ICrashReporter
    {
        public bool CollectionEnabled { get; set; } = true;

        public bool ReportUncaughtExceptionsAsFatal { get; set; }

        public void Log(string message)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));

            Debug.Log(message);
        }

        public void RecordException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));

            Debug.LogException(exception);
        }

        public void SetCustomKey(string key, string value)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            Debug.Log($"Crashlytics custom key: {key} = {value}");
        }

        public void SetUserId(string? userId)
        {
            Debug.Log($"Crashlytics user id: {userId}");
        }
    }
}
