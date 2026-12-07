using System;
using CrashlyticsSdk = Firebase.Crashlytics.Crashlytics;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public sealed class FirebaseCrashlyticsReporter : ICrashReporter
    {
        public bool CollectionEnabled
        {
            get => CrashlyticsSdk.IsCrashlyticsCollectionEnabled;
            set
            {
                var changed = CrashlyticsSdk.IsCrashlyticsCollectionEnabled != value;
                CrashlyticsSdk.IsCrashlyticsCollectionEnabled = value;
                if (changed)
                    CollectionEnabledChanged?.Invoke(value);
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get => CrashlyticsSdk.ReportUncaughtExceptionsAsFatal;
            set
            {
                var changed = CrashlyticsSdk.ReportUncaughtExceptionsAsFatal != value;
                CrashlyticsSdk.ReportUncaughtExceptionsAsFatal = value;
                if (changed)
                    ReportUncaughtExceptionsAsFatalChanged?.Invoke(value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public ICrashReporter Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            CrashlyticsSdk.Log(message);
            return this;
        }

        public ICrashReporter RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            CrashlyticsSdk.LogException(exception);
            return this;
        }

        public ICrashReporter SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            CrashlyticsSdk.SetCustomKey(key, value);
            return this;
        }

        public ICrashReporter SetUserId(string? userId)
        {
            CrashlyticsSdk.SetUserId(userId ?? string.Empty);
            return this;
        }
    }
}
