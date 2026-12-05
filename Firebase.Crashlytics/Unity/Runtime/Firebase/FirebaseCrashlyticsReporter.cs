using System;
using CrashlyticsSdk = Firebase.Crashlytics.Crashlytics;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public sealed class FirebaseCrashlyticsReporter : ICrashReporter
    {
        public bool CollectionEnabled
        {
            get => CrashlyticsSdk.IsCrashlyticsCollectionEnabled;
            set => CrashlyticsSdk.IsCrashlyticsCollectionEnabled = value;
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get => CrashlyticsSdk.ReportUncaughtExceptionsAsFatal;
            set => CrashlyticsSdk.ReportUncaughtExceptionsAsFatal = value;
        }

        public void Log(string message)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));

            CrashlyticsSdk.Log(message);
        }

        public void RecordException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));

            CrashlyticsSdk.LogException(exception);
        }

        public void SetCustomKey(string key, string value)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            CrashlyticsSdk.SetCustomKey(key, value);
        }

        public void SetUserId(string? userId)
        {
            CrashlyticsSdk.SetUserId(userId ?? string.Empty);
        }
    }
}
