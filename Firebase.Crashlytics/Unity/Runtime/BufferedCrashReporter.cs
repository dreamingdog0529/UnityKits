using System;
using System.Collections.Generic;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class BufferedCrashReporter : ICrashReporter
    {
        public const int DefaultBufferCapacity = 1024;

        private readonly object _gate = new();
        private readonly Queue<Action<ICrashReporter>> _bufferedCalls = new();
        private ICrashReporter? _current;
        private bool _isActivating;
        private bool _collectionEnabled = true;
        private bool _collectionEnabledAssigned;
        private bool _reportUncaughtExceptionsAsFatal;
        private bool _reportUncaughtExceptionsAsFatalAssigned;
        private int _droppedCount;

        public BufferedCrashReporter(int bufferCapacity = DefaultBufferCapacity)
        {
            if (bufferCapacity <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(bufferCapacity),
                    bufferCapacity,
                    "Buffer capacity must be positive."
                );

            BufferCapacity = bufferCapacity;
        }

        public int BufferCapacity { get; }

        public int BufferedCount
        {
            get
            {
                lock (_gate)
                    return _bufferedCalls.Count;
            }
        }

        public int DroppedCount
        {
            get
            {
                lock (_gate)
                    return _droppedCount;
            }
        }

        public bool IsBuffering
        {
            get
            {
                lock (_gate)
                    return _current is null && !_isActivating;
            }
        }

        public bool IsActive
        {
            get
            {
                lock (_gate)
                    return _current is not null;
            }
        }

        public bool CollectionEnabled
        {
            get
            {
                ICrashReporter? current;
                bool fallback;
                lock (_gate)
                {
                    current = _isActivating ? null : _current;
                    fallback = _collectionEnabled;
                }

                return current is not null ? current.CollectionEnabled : fallback;
            }
            set
            {
                ICrashReporter? current;
                bool changed;
                lock (_gate)
                {
                    var previous = _isActivating || _current is null ? _collectionEnabled : _current.CollectionEnabled;
                    _collectionEnabled = value;
                    _collectionEnabledAssigned = true;
                    current = _isActivating ? null : _current;
                    changed = previous != value;
                }

                if (current is not null)
                    current.CollectionEnabled = value;

                if (changed)
                    CollectionEnabledChanged?.Invoke(value);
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
                    current = _isActivating ? null : _current;
                    fallback = _reportUncaughtExceptionsAsFatal;
                }

                return current is not null ? current.ReportUncaughtExceptionsAsFatal : fallback;
            }
            set
            {
                ICrashReporter? current;
                bool changed;
                lock (_gate)
                {
                    var previous =
                        _isActivating || _current is null
                            ? _reportUncaughtExceptionsAsFatal
                            : _current.ReportUncaughtExceptionsAsFatal;
                    _reportUncaughtExceptionsAsFatal = value;
                    _reportUncaughtExceptionsAsFatalAssigned = true;
                    current = _isActivating ? null : _current;
                    changed = previous != value;
                }

                if (current is not null)
                    current.ReportUncaughtExceptionsAsFatal = value;

                if (changed)
                    ReportUncaughtExceptionsAsFatalChanged?.Invoke(value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public BufferedCrashReporter Activate(ICrashReporter reporter)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));
            if (ReferenceEquals(reporter, this))
                throw new ArgumentException("Cannot activate a buffered reporter with itself.", nameof(reporter));

            bool applyCollectionEnabled;
            bool collectionEnabled;
            bool applyReportUncaughtExceptionsAsFatal;
            bool reportUncaughtExceptionsAsFatal;
            Action<ICrashReporter>[] bufferedCalls;

            lock (_gate)
            {
                _isActivating = true;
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
                    for (var i = 0; i < bufferedCalls.Length; i++)
                        bufferedCalls[i](reporter);

                    bool settingsChanged;
                    lock (_gate)
                    {
                        settingsChanged =
                            _collectionEnabledAssigned != applyCollectionEnabled
                            || _collectionEnabled != collectionEnabled
                            || _reportUncaughtExceptionsAsFatalAssigned != applyReportUncaughtExceptionsAsFatal
                            || _reportUncaughtExceptionsAsFatal != reportUncaughtExceptionsAsFatal;

                        if (!settingsChanged && _bufferedCalls.Count == 0)
                        {
                            _current = reporter;
                            _isActivating = false;
                            return this;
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
                    _isActivating = false;

                throw;
            }
        }

        public BufferedCrashReporter DiscardToNoOp()
        {
            lock (_gate)
            {
                _bufferedCalls.Clear();
                _current = NullCrashReporter.Instance;
                _isActivating = false;
            }

            return this;
        }

        public ICrashReporter Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            Dispatch(reporter => reporter.Log(message));
            return this;
        }

        public ICrashReporter RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            Dispatch(reporter => reporter.RecordException(exception));
            return this;
        }

        public ICrashReporter SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            Dispatch(reporter => reporter.SetCustomKey(key, value));
            return this;
        }

        public ICrashReporter SetUserId(string? userId)
        {
            Dispatch(reporter => reporter.SetUserId(userId));
            return this;
        }

        private void Dispatch(Action<ICrashReporter> call)
        {
            ICrashReporter? current;
            lock (_gate)
            {
                current = _isActivating ? null : _current;
                if (current is null)
                {
                    if (_bufferedCalls.Count == BufferCapacity)
                    {
                        _bufferedCalls.Dequeue();
                        _droppedCount++;
                    }

                    _bufferedCalls.Enqueue(call);
                }
            }

            if (current is not null)
                call(current);
        }
    }
}
