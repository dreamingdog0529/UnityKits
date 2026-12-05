using System;
using System.Collections.Generic;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class SwitchableCrashReporter : ICrashReporter
    {
        private const int BufferedCallCapacity = 1024;

        private readonly object _gate = new();
        private readonly Queue<Action<ICrashReporter>> _bufferedCalls = new();
        private ICrashReporter? _current;
        private bool _isSwitching;
        private bool _collectionEnabled = true;
        private bool _collectionEnabledAssigned;
        private bool _reportUncaughtExceptionsAsFatal;
        private bool _reportUncaughtExceptionsAsFatalAssigned;

        public bool CollectionEnabled
        {
            get
            {
                ICrashReporter? current;
                bool fallback;
                lock (_gate)
                {
                    current = _isSwitching ? null : _current;
                    fallback = _collectionEnabled;
                }

                return current != null ? current.CollectionEnabled : fallback;
            }
            set
            {
                ICrashReporter? current;
                lock (_gate)
                {
                    _collectionEnabled = value;
                    _collectionEnabledAssigned = true;
                    current = _isSwitching ? null : _current;
                }

                if (current != null)
                    current.CollectionEnabled = value;
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get
            {
                ICrashReporter? current;
                bool fallback;
                lock (_gate)
                {
                    current = _isSwitching ? null : _current;
                    fallback = _reportUncaughtExceptionsAsFatal;
                }

                return current != null ? current.ReportUncaughtExceptionsAsFatal : fallback;
            }
            set
            {
                ICrashReporter? current;
                lock (_gate)
                {
                    _reportUncaughtExceptionsAsFatal = value;
                    _reportUncaughtExceptionsAsFatalAssigned = true;
                    current = _isSwitching ? null : _current;
                }

                if (current != null)
                    current.ReportUncaughtExceptionsAsFatal = value;
            }
        }

        public void SwitchTo(ICrashReporter reporter)
        {
            if (reporter == null)
                throw new ArgumentNullException(nameof(reporter));

            bool applyCollectionEnabled;
            bool collectionEnabled;
            bool applyReportUncaughtExceptionsAsFatal;
            bool reportUncaughtExceptionsAsFatal;
            Action<ICrashReporter>[] bufferedCalls;

            lock (_gate)
            {
                _isSwitching = true;
                applyCollectionEnabled = _collectionEnabledAssigned;
                collectionEnabled = _collectionEnabled;
                applyReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatalAssigned;
                reportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal;
                bufferedCalls = _bufferedCalls.ToArray();
                _bufferedCalls.Clear();
            }

            try
            {
                if (applyCollectionEnabled)
                    reporter.CollectionEnabled = collectionEnabled;
                if (applyReportUncaughtExceptionsAsFatal)
                    reporter.ReportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;

                while (true)
                {
                    foreach (var bufferedCall in bufferedCalls)
                        bufferedCall(reporter);

                    bool settingsChanged;
                    lock (_gate)
                    {
                        settingsChanged = _collectionEnabledAssigned != applyCollectionEnabled || _collectionEnabled != collectionEnabled || _reportUncaughtExceptionsAsFatalAssigned != applyReportUncaughtExceptionsAsFatal || _reportUncaughtExceptionsAsFatal != reportUncaughtExceptionsAsFatal;

                        if (!settingsChanged && _bufferedCalls.Count == 0)
                        {
                            _current = reporter;
                            _isSwitching = false;
                            return;
                        }

                        if (settingsChanged)
                        {
                            applyCollectionEnabled = _collectionEnabledAssigned;
                            collectionEnabled = _collectionEnabled;
                            applyReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatalAssigned;
                            reportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal;
                        }

                        bufferedCalls = _bufferedCalls.ToArray();
                        _bufferedCalls.Clear();
                    }

                    if (settingsChanged)
                    {
                        if (applyCollectionEnabled)
                            reporter.CollectionEnabled = collectionEnabled;
                        if (applyReportUncaughtExceptionsAsFatal)
                            reporter.ReportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;
                    }
                }
            }
            catch
            {
                lock (_gate)
                {
                    _isSwitching = false;
                }

                throw;
            }
        }

        public void Log(string message)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));

            Dispatch(reporter => reporter.Log(message));
        }

        public void RecordException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));

            Dispatch(reporter => reporter.RecordException(exception));
        }

        public void SetCustomKey(string key, string value)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            Dispatch(reporter => reporter.SetCustomKey(key, value));
        }

        public void SetUserId(string? userId)
        {
            Dispatch(reporter => reporter.SetUserId(userId));
        }

        private void Dispatch(Action<ICrashReporter> call)
        {
            ICrashReporter? current;
            lock (_gate)
            {
                current = _isSwitching ? null : _current;
                if (current == null)
                {
                    if (_bufferedCalls.Count == BufferedCallCapacity)
                        _bufferedCalls.Dequeue();
                    _bufferedCalls.Enqueue(call);
                }
            }

            if (current != null)
                call(current);
        }
    }
}
