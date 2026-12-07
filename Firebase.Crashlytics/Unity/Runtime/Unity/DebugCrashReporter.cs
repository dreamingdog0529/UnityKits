using System;

namespace UnityKits.Firebase.Crashlytics.Unity
{
    public sealed class DebugCrashReporter : ICrashReporter
    {
        private bool _collectionEnabled = true;
        private bool _reportUncaughtExceptionsAsFatal;

        public bool CollectionEnabled
        {
            get => _collectionEnabled;
            set
            {
                if (_collectionEnabled == value)
                    return;

                _collectionEnabled = value;
                CollectionEnabledChanged?.Invoke(value);
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get => _reportUncaughtExceptionsAsFatal;
            set
            {
                if (_reportUncaughtExceptionsAsFatal == value)
                    return;

                _reportUncaughtExceptionsAsFatal = value;
                ReportUncaughtExceptionsAsFatalChanged?.Invoke(value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public ICrashReporter Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            UnityEngine.Debug.Log(message);
            return this;
        }

        public ICrashReporter RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            UnityEngine.Debug.LogException(exception);
            return this;
        }

        public ICrashReporter SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            UnityEngine.Debug.Log($"Crashlytics custom key: {key} = {value}");
            return this;
        }

        public ICrashReporter SetUserId(string? userId)
        {
            UnityEngine.Debug.Log($"Crashlytics user id: {userId}");
            return this;
        }
    }
}
