using System;
using System.Collections.Generic;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    internal sealed class FakeCrashReporter : ICrashReporter
    {
        private readonly object _gate = new();
        private readonly List<string> _logs = new();
        private readonly List<Exception> _exceptions = new();
        private readonly Dictionary<string, string> _customKeys = new();
        private readonly List<string> _callOrder = new();
        private bool _collectionEnabled = true;
        private bool _reportUncaughtExceptionsAsFatal;
        private string? _userId;

        public IReadOnlyList<string> Logs
        {
            get
            {
                lock (_gate)
                    return _logs.ToArray();
            }
        }

        public IReadOnlyList<Exception> Exceptions
        {
            get
            {
                lock (_gate)
                    return _exceptions.ToArray();
            }
        }

        public IReadOnlyDictionary<string, string> CustomKeys
        {
            get
            {
                lock (_gate)
                    return new Dictionary<string, string>(_customKeys);
            }
        }

        public IReadOnlyList<string> CallOrder
        {
            get
            {
                lock (_gate)
                    return _callOrder.ToArray();
            }
        }

        public string? UserId
        {
            get
            {
                lock (_gate)
                    return _userId;
            }
        }

        public bool CollectionEnabled
        {
            get
            {
                lock (_gate)
                    return _collectionEnabled;
            }
            set
            {
                bool changed;
                lock (_gate)
                {
                    changed = _collectionEnabled != value;
                    _collectionEnabled = value;
                }

                if (changed)
                    CollectionEnabledChanged?.Invoke(value);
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
                bool changed;
                lock (_gate)
                {
                    changed = _reportUncaughtExceptionsAsFatal != value;
                    _reportUncaughtExceptionsAsFatal = value;
                }

                if (changed)
                    ReportUncaughtExceptionsAsFatalChanged?.Invoke(value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public ICrashReporter Log(string message)
        {
            ArgumentNullException.ThrowIfNull(message);

            lock (_gate)
            {
                _logs.Add(message);
                _callOrder.Add($"Log:{message}");
            }

            return this;
        }

        public ICrashReporter RecordException(Exception exception)
        {
            ArgumentNullException.ThrowIfNull(exception);

            lock (_gate)
            {
                _exceptions.Add(exception);
                _callOrder.Add($"RecordException:{exception.GetType().Name}");
            }

            return this;
        }

        public ICrashReporter SetCustomKey(string key, string value)
        {
            ArgumentNullException.ThrowIfNull(key);
            ArgumentNullException.ThrowIfNull(value);

            lock (_gate)
            {
                _customKeys[key] = value;
                _callOrder.Add($"SetCustomKey:{key}={value}");
            }

            return this;
        }

        public ICrashReporter SetUserId(string? userId)
        {
            lock (_gate)
            {
                _userId = userId;
                _callOrder.Add($"SetUserId:{userId}");
            }

            return this;
        }
    }
}
