using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using UnityKits.Firebase.Crashlytics.Tests.StandIns;

[assembly: SuppressMessage(
    "Performance",
    "CA1510:Use ArgumentNullException throw helper",
    Scope = "namespaceanddescendants",
    Target = "~N:UnityKits.Firebase.Crashlytics.Firebase",
    Justification = "Linked netstandard2.1 Unity Runtime files are compiled as-is without modification."
)]

namespace Firebase.Crashlytics
{
    public static class Crashlytics
    {
        public static bool IsCrashlyticsCollectionEnabled
        {
            get => FirebaseCrashlyticsSdkStandIn.GetCollectionEnabled();
            set => FirebaseCrashlyticsSdkStandIn.SetCollectionEnabled(value);
        }

        public static bool ReportUncaughtExceptionsAsFatal
        {
            get => FirebaseCrashlyticsSdkStandIn.GetReportUncaughtExceptionsAsFatal();
            set => FirebaseCrashlyticsSdkStandIn.SetReportUncaughtExceptionsAsFatal(value);
        }

        public static void Log(string message) => FirebaseCrashlyticsSdkStandIn.InvokeLog(message);

        public static void LogException(Exception exception) =>
            FirebaseCrashlyticsSdkStandIn.InvokeLogException(exception);

        public static void SetCustomKey(string key, string value) =>
            FirebaseCrashlyticsSdkStandIn.InvokeSetCustomKey(key, value);

        public static void SetUserId(string identifier) => FirebaseCrashlyticsSdkStandIn.InvokeSetUserId(identifier);
    }
}

namespace UnityKits.Firebase.Crashlytics.Tests.StandIns
{
    internal static class FirebaseCrashlyticsSdkStandIn
    {
        private static readonly object _gate = new();
        private static readonly List<string> _logs = new();
        private static readonly List<Exception> _exceptions = new();
        private static readonly List<(string Key, string Value)> _customKeys = new();
        private static readonly List<string> _userIds = new();
        private static readonly List<string> _callOrder = new();
        private static bool _collectionEnabled = true;
        private static bool _reportUncaughtExceptionsAsFatal;
        private static string? _userId;
        private static Exception? _throwOnGetCollectionEnabled;
        private static Exception? _throwOnSetCollectionEnabled;
        private static Exception? _throwOnGetReportUncaughtExceptionsAsFatal;
        private static Exception? _throwOnSetReportUncaughtExceptionsAsFatal;
        private static Exception? _throwOnLog;
        private static Exception? _throwOnLogException;
        private static Exception? _throwOnSetCustomKey;
        private static Exception? _throwOnSetUserId;

        public static bool CollectionEnabled
        {
            get
            {
                lock (_gate)
                    return _collectionEnabled;
            }
            set
            {
                lock (_gate)
                    _collectionEnabled = value;
            }
        }

        public static bool ReportUncaughtExceptionsAsFatal
        {
            get
            {
                lock (_gate)
                    return _reportUncaughtExceptionsAsFatal;
            }
            set
            {
                lock (_gate)
                    _reportUncaughtExceptionsAsFatal = value;
            }
        }

        public static string? UserId
        {
            get
            {
                lock (_gate)
                    return _userId;
            }
        }

        public static IReadOnlyList<string> Logs
        {
            get
            {
                lock (_gate)
                    return _logs.ToArray();
            }
        }

        public static IReadOnlyList<Exception> Exceptions
        {
            get
            {
                lock (_gate)
                    return _exceptions.ToArray();
            }
        }

        public static IReadOnlyList<(string Key, string Value)> CustomKeys
        {
            get
            {
                lock (_gate)
                    return _customKeys.ToArray();
            }
        }

        public static IReadOnlyList<string> UserIds
        {
            get
            {
                lock (_gate)
                    return _userIds.ToArray();
            }
        }

        public static IReadOnlyList<string> CallOrder
        {
            get
            {
                lock (_gate)
                    return _callOrder.ToArray();
            }
        }

        public static Exception? ThrowOnGetCollectionEnabled
        {
            get
            {
                lock (_gate)
                    return _throwOnGetCollectionEnabled;
            }
            set
            {
                lock (_gate)
                    _throwOnGetCollectionEnabled = value;
            }
        }

        public static Exception? ThrowOnSetCollectionEnabled
        {
            get
            {
                lock (_gate)
                    return _throwOnSetCollectionEnabled;
            }
            set
            {
                lock (_gate)
                    _throwOnSetCollectionEnabled = value;
            }
        }

        public static Exception? ThrowOnGetReportUncaughtExceptionsAsFatal
        {
            get
            {
                lock (_gate)
                    return _throwOnGetReportUncaughtExceptionsAsFatal;
            }
            set
            {
                lock (_gate)
                    _throwOnGetReportUncaughtExceptionsAsFatal = value;
            }
        }

        public static Exception? ThrowOnSetReportUncaughtExceptionsAsFatal
        {
            get
            {
                lock (_gate)
                    return _throwOnSetReportUncaughtExceptionsAsFatal;
            }
            set
            {
                lock (_gate)
                    _throwOnSetReportUncaughtExceptionsAsFatal = value;
            }
        }

        public static Exception? ThrowOnLog
        {
            get
            {
                lock (_gate)
                    return _throwOnLog;
            }
            set
            {
                lock (_gate)
                    _throwOnLog = value;
            }
        }

        public static Exception? ThrowOnLogException
        {
            get
            {
                lock (_gate)
                    return _throwOnLogException;
            }
            set
            {
                lock (_gate)
                    _throwOnLogException = value;
            }
        }

        public static Exception? ThrowOnSetCustomKey
        {
            get
            {
                lock (_gate)
                    return _throwOnSetCustomKey;
            }
            set
            {
                lock (_gate)
                    _throwOnSetCustomKey = value;
            }
        }

        public static Exception? ThrowOnSetUserId
        {
            get
            {
                lock (_gate)
                    return _throwOnSetUserId;
            }
            set
            {
                lock (_gate)
                    _throwOnSetUserId = value;
            }
        }

        public static void Reset()
        {
            lock (_gate)
            {
                _logs.Clear();
                _exceptions.Clear();
                _customKeys.Clear();
                _userIds.Clear();
                _callOrder.Clear();
                _collectionEnabled = true;
                _reportUncaughtExceptionsAsFatal = false;
                _userId = null;
                _throwOnGetCollectionEnabled = null;
                _throwOnSetCollectionEnabled = null;
                _throwOnGetReportUncaughtExceptionsAsFatal = null;
                _throwOnSetReportUncaughtExceptionsAsFatal = null;
                _throwOnLog = null;
                _throwOnLogException = null;
                _throwOnSetCustomKey = null;
                _throwOnSetUserId = null;
            }
        }

        internal static bool GetCollectionEnabled()
        {
            lock (_gate)
            {
                if (_throwOnGetCollectionEnabled is not null)
                    throw _throwOnGetCollectionEnabled;

                return _collectionEnabled;
            }
        }

        internal static void SetCollectionEnabled(bool value)
        {
            lock (_gate)
            {
                if (_throwOnSetCollectionEnabled is not null)
                    throw _throwOnSetCollectionEnabled;

                _collectionEnabled = value;
                _callOrder.Add($"SetCollectionEnabled:{value}");
            }
        }

        internal static bool GetReportUncaughtExceptionsAsFatal()
        {
            lock (_gate)
            {
                if (_throwOnGetReportUncaughtExceptionsAsFatal is not null)
                    throw _throwOnGetReportUncaughtExceptionsAsFatal;

                return _reportUncaughtExceptionsAsFatal;
            }
        }

        internal static void SetReportUncaughtExceptionsAsFatal(bool value)
        {
            lock (_gate)
            {
                if (_throwOnSetReportUncaughtExceptionsAsFatal is not null)
                    throw _throwOnSetReportUncaughtExceptionsAsFatal;

                _reportUncaughtExceptionsAsFatal = value;
                _callOrder.Add($"SetReportUncaughtExceptionsAsFatal:{value}");
            }
        }

        internal static void InvokeLog(string message)
        {
            lock (_gate)
            {
                if (_throwOnLog is not null)
                    throw _throwOnLog;

                _logs.Add(message);
                _callOrder.Add($"Log:{message}");
            }
        }

        internal static void InvokeLogException(Exception exception)
        {
            lock (_gate)
            {
                if (_throwOnLogException is not null)
                    throw _throwOnLogException;

                _exceptions.Add(exception);
                _callOrder.Add($"LogException:{exception.GetType().Name}");
            }
        }

        internal static void InvokeSetCustomKey(string key, string value)
        {
            lock (_gate)
            {
                if (_throwOnSetCustomKey is not null)
                    throw _throwOnSetCustomKey;

                _customKeys.Add((key, value));
                _callOrder.Add($"SetCustomKey:{key}={value}");
            }
        }

        internal static void InvokeSetUserId(string identifier)
        {
            lock (_gate)
            {
                if (_throwOnSetUserId is not null)
                    throw _throwOnSetUserId;

                _userId = identifier;
                _userIds.Add(identifier);
                _callOrder.Add($"SetUserId:{identifier}");
            }
        }
    }
}
