using System;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class SwitchableCrashReporter : ICrashReporter
    {
        private volatile ICrashReporter _current = NullCrashReporter.Instance;
        private bool _collectionEnabled;
        private bool _collectionEnabledAssigned;
        private bool _reportUncaughtExceptionsAsFatal;
        private bool _reportUncaughtExceptionsAsFatalAssigned;

        public bool CollectionEnabled
        {
            get => _current.CollectionEnabled;
            set
            {
                _collectionEnabled = value;
                _collectionEnabledAssigned = true;
                _current.CollectionEnabled = value;
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get => _current.ReportUncaughtExceptionsAsFatal;
            set
            {
                _reportUncaughtExceptionsAsFatal = value;
                _reportUncaughtExceptionsAsFatalAssigned = true;
                _current.ReportUncaughtExceptionsAsFatal = value;
            }
        }

        public void SwitchTo(ICrashReporter reporter)
        {
            if (reporter == null)
                throw new ArgumentNullException(nameof(reporter));

            if (_collectionEnabledAssigned)
                reporter.CollectionEnabled = _collectionEnabled;
            if (_reportUncaughtExceptionsAsFatalAssigned)
                reporter.ReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal;

            _current = reporter;
        }

        public void Log(string message)
        {
            _current.Log(message);
        }

        public void RecordException(Exception exception)
        {
            _current.RecordException(exception);
        }

        public void SetCustomKey(string key, string value)
        {
            _current.SetCustomKey(key, value);
        }

        public void SetUserId(string? userId)
        {
            _current.SetUserId(userId);
        }
    }
}
