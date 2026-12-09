using System;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class DebugCrashReporter : ICrashReporter
    {
        private readonly object _gate = new();
        private bool _collectionEnabled = true;
        private bool _reportUncaughtExceptionsAsFatal;

        public bool CollectionEnabled
        {
            get
            {
                lock (_gate)
                    return _collectionEnabled;
            }
            set
            {
                lock (_gate)
                {
                    if (_collectionEnabled == value)
                        return;

                    _collectionEnabled = value;
                }

                RaiseBoolEvent(CollectionEnabledChanged, value);
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get
            {
                lock (_gate)
                    return _reportUncaughtExceptionsAsFatal;
            }
            set
            {
                lock (_gate)
                {
                    if (_reportUncaughtExceptionsAsFatal == value)
                        return;

                    _reportUncaughtExceptionsAsFatal = value;
                }

                RaiseBoolEvent(ReportUncaughtExceptionsAsFatalChanged, value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public void Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            UnityEngine.Debug.Log(message);
        }

        public void RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            UnityEngine.Debug.LogException(exception);
        }

        public void SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            UnityEngine.Debug.Log($"Crashlytics custom key: {key} = {value}");
        }

        public void SetUserId(string? userId)
        {
            UnityEngine.Debug.Log($"Crashlytics user id: {userId ?? string.Empty}");
        }

        private static void RaiseBoolEvent(Action<bool>? handler, bool value)
        {
            if (handler is null)
                return;

            var delegates = handler.GetInvocationList();
            for (var i = 0; i < delegates.Length; i++)
            {
                try
                {
                    ((Action<bool>)delegates[i])(value);
                }
                catch (Exception) { }
            }
        }
    }
}
