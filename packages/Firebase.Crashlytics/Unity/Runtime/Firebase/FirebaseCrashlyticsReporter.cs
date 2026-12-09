using System;
using CrashlyticsSdk = Firebase.Crashlytics.Crashlytics;

namespace UnityKits.Firebase.Crashlytics.Firebase
{
    public sealed class FirebaseCrashlyticsReporter : ICrashReporter
    {
        private readonly object _gate = new();
        private bool _collectionEnabled = true;
        private bool _reportUncaughtExceptionsAsFatal;

        public bool CollectionEnabled
        {
            get
            {
                try
                {
                    var value = CrashlyticsSdk.IsCrashlyticsCollectionEnabled;
                    lock (_gate)
                        _collectionEnabled = value;
                    return value;
                }
                catch (Exception)
                {
                    lock (_gate)
                        return _collectionEnabled;
                }
            }
            set
            {
                bool changed;
                lock (_gate)
                {
                    try
                    {
                        var previous = CrashlyticsSdk.IsCrashlyticsCollectionEnabled;
                        CrashlyticsSdk.IsCrashlyticsCollectionEnabled = value;
                        _collectionEnabled = value;
                        changed = previous != value;
                    }
                    catch (Exception)
                    {
                        changed = _collectionEnabled != value;
                        _collectionEnabled = value;
                    }
                }

                if (changed)
                    RaiseBoolEvent(CollectionEnabledChanged, value);
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get
            {
                try
                {
                    var value = CrashlyticsSdk.ReportUncaughtExceptionsAsFatal;
                    lock (_gate)
                        _reportUncaughtExceptionsAsFatal = value;
                    return value;
                }
                catch (Exception)
                {
                    lock (_gate)
                        return _reportUncaughtExceptionsAsFatal;
                }
            }
            set
            {
                bool changed;
                lock (_gate)
                {
                    try
                    {
                        var previous = CrashlyticsSdk.ReportUncaughtExceptionsAsFatal;
                        CrashlyticsSdk.ReportUncaughtExceptionsAsFatal = value;
                        _reportUncaughtExceptionsAsFatal = value;
                        changed = previous != value;
                    }
                    catch (Exception)
                    {
                        changed = _reportUncaughtExceptionsAsFatal != value;
                        _reportUncaughtExceptionsAsFatal = value;
                    }
                }

                if (changed)
                    RaiseBoolEvent(ReportUncaughtExceptionsAsFatalChanged, value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public void Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            try
            {
                CrashlyticsSdk.Log(message);
            }
            catch (Exception) { }
        }

        public void RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            try
            {
                CrashlyticsSdk.LogException(exception);
            }
            catch (Exception) { }
        }

        public void SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            try
            {
                CrashlyticsSdk.SetCustomKey(key, value);
            }
            catch (Exception) { }
        }

        public void SetUserId(string? userId)
        {
            try
            {
                CrashlyticsSdk.SetUserId(userId ?? string.Empty);
            }
            catch (Exception) { }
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
