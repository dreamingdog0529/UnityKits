using System;
using System.Collections.Generic;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class FakeCrashReporter : ICrashReporter
    {
        private readonly object _gate = new();
        private readonly List<string> _logs = new();
        private readonly List<Exception> _exceptions = new();
        private readonly Dictionary<string, string> _customKeys = new();
        private readonly List<string> _callOrder = new();

        public bool CollectionEnabled { get; set; } = true;

        public bool ReportUncaughtExceptionsAsFatal { get; set; }

        public string? UserId { get; private set; }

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

        public IReadOnlyList<string> CallOrder
        {
            get
            {
                lock (_gate)
                    return _callOrder.ToArray();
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

        public void Log(string message)
        {
            if (message == null)
                throw new ArgumentNullException(nameof(message));

            lock (_gate)
            {
                _logs.Add(message);
                _callOrder.Add($"Log:{message}");
            }
        }

        public void RecordException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));

            lock (_gate)
            {
                _exceptions.Add(exception);
                _callOrder.Add($"RecordException:{exception.GetType().Name}");
            }
        }

        public void SetCustomKey(string key, string value)
        {
            if (key == null)
                throw new ArgumentNullException(nameof(key));
            if (value == null)
                throw new ArgumentNullException(nameof(value));

            lock (_gate)
            {
                _customKeys[key] = value;
                _callOrder.Add($"SetCustomKey:{key}={value}");
            }
        }

        public void SetUserId(string? userId)
        {
            lock (_gate)
            {
                UserId = userId;
                _callOrder.Add($"SetUserId:{userId}");
            }
        }
    }
}
