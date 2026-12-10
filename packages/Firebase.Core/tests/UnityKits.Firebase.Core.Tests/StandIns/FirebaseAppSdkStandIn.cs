// Disambiguate Firebase.LogLevel vs Microsoft.Extensions.Logging.LogLevel when compiling unmodified FirebaseAppBackend.cs.
global using LogLevel = Firebase.LogLevel;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Firebase;

[assembly: SuppressMessage(
    "Performance",
    "CA1848:Use the LoggerMessage delegates",
    Scope = "type",
    Target = "~T:UnityKits.Firebase.Core.App.FirebaseAppBackend",
    Justification = "Linked production Unity Runtime file is compiled as-is without modification."
)]

namespace UnityEngine
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class OnEnteringPlayModeAttribute : Attribute { }

    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public sealed class OnExitingPlayModeAttribute : Attribute { }
}

namespace Firebase
{
    public enum DependencyStatus
    {
        Available = 0,
        UnavailableDisabled = 1,
        UnavailableInvalid = 2,
        UnavilableMissing = 3,
        UnavailablePermission = 4,
        UnavailableUpdaterequired = 5,
        UnavailableUpdating = 6,
        UnavailableOther = 7,
    }

    public enum LogLevel
    {
        Verbose = 0,
        Debug = 1,
        Info = 2,
        Warning = 3,
        Error = 4,
        Assert = 5,
    }

    public sealed class AppOptions
    {
        public string? ProjectId { get; set; }

        public string? AppId { get; set; }
    }

    public sealed class FirebaseApp
    {
        internal FirebaseApp(string name, AppOptions? options = null)
        {
            Name = name;
            Options = options;
        }

        public string Name { get; }

        public AppOptions? Options { get; }

        public static LogLevel LogLevel
        {
            get => UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.LogLevel;
            set => UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.SetLogLevel(value);
        }

        public static FirebaseApp? DefaultInstance =>
            UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.GetDefaultInstance();

        public static Task<DependencyStatus> CheckAndFixDependenciesAsync() =>
            UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.InvokeCheckAndFixDependenciesAsync();

        public static FirebaseApp? GetInstance(string name) =>
            UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.InvokeGetInstance(name);

        public static FirebaseApp? Create(AppOptions options) =>
            UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.InvokeCreate(options);

        public static FirebaseApp? Create(AppOptions options, string name) =>
            UnityKits.Firebase.Core.Tests.StandIns.FirebaseAppSdkStandIn.InvokeCreate(options, name);
    }
}

namespace UnityKits.Firebase.Core.Tests.StandIns
{
    internal static class FirebaseAppSdkStandIn
    {
        private static readonly object _gate = new();
        private static readonly Dictionary<string, FirebaseApp> _namedInstances = new(StringComparer.Ordinal);
        private static readonly List<string> _getInstanceCalls = new();
        private static readonly List<AppOptions> _createWithOptionsCalls = new();
        private static readonly List<(AppOptions Options, string Name)> _createNamedCalls = new();
        private static readonly List<LogLevel> _logLevelSetHistory = new();
        private static int _checkDependenciesCallCount;
        private static int _defaultInstanceReadCount;
        private static LogLevel _logLevel = LogLevel.Info;
        private static FirebaseApp? _defaultInstance;
        private static Func<Task<DependencyStatus>>? _checkDependenciesHandler;
        private static Func<string, FirebaseApp?>? _getInstanceHandler;
        private static Func<AppOptions, FirebaseApp?>? _createWithOptionsHandler;
        private static Func<AppOptions, string, FirebaseApp?>? _createNamedHandler;

        public static Func<Task<DependencyStatus>>? CheckDependenciesHandler
        {
            get
            {
                lock (_gate)
                    return _checkDependenciesHandler;
            }
            set
            {
                lock (_gate)
                    _checkDependenciesHandler = value;
            }
        }

        public static Func<string, FirebaseApp?>? GetInstanceHandler
        {
            get
            {
                lock (_gate)
                    return _getInstanceHandler;
            }
            set
            {
                lock (_gate)
                    _getInstanceHandler = value;
            }
        }

        public static Func<AppOptions, FirebaseApp?>? CreateWithOptionsHandler
        {
            get
            {
                lock (_gate)
                    return _createWithOptionsHandler;
            }
            set
            {
                lock (_gate)
                    _createWithOptionsHandler = value;
            }
        }

        public static Func<AppOptions, string, FirebaseApp?>? CreateNamedHandler
        {
            get
            {
                lock (_gate)
                    return _createNamedHandler;
            }
            set
            {
                lock (_gate)
                    _createNamedHandler = value;
            }
        }

        public static FirebaseApp? DefaultInstance
        {
            get
            {
                lock (_gate)
                    return _defaultInstance;
            }
            set
            {
                lock (_gate)
                    _defaultInstance = value;
            }
        }

        public static LogLevel LogLevel
        {
            get
            {
                lock (_gate)
                    return _logLevel;
            }
            set
            {
                lock (_gate)
                    _logLevel = value;
            }
        }

        public static int CheckDependenciesCallCount
        {
            get
            {
                lock (_gate)
                    return _checkDependenciesCallCount;
            }
        }

        public static int DefaultInstanceReadCount
        {
            get
            {
                lock (_gate)
                    return _defaultInstanceReadCount;
            }
        }

        public static IReadOnlyList<string> GetInstanceCalls
        {
            get
            {
                lock (_gate)
                    return _getInstanceCalls.ToArray();
            }
        }

        public static IReadOnlyList<AppOptions> CreateWithOptionsCalls
        {
            get
            {
                lock (_gate)
                    return _createWithOptionsCalls.ToArray();
            }
        }

        public static IReadOnlyList<(AppOptions Options, string Name)> CreateNamedCalls
        {
            get
            {
                lock (_gate)
                    return _createNamedCalls.ToArray();
            }
        }

        public static IReadOnlyList<LogLevel> LogLevelSetHistory
        {
            get
            {
                lock (_gate)
                    return _logLevelSetHistory.ToArray();
            }
        }

        public static FirebaseApp CreateInstance(string name = "[DEFAULT]", AppOptions? options = null)
        {
            return new FirebaseApp(name, options);
        }

        public static void RegisterNamedInstance(string name, FirebaseApp app)
        {
            lock (_gate)
            {
                _namedInstances[name] = app;
            }
        }

        public static void Reset()
        {
            lock (_gate)
            {
                _namedInstances.Clear();
                _getInstanceCalls.Clear();
                _createWithOptionsCalls.Clear();
                _createNamedCalls.Clear();
                _logLevelSetHistory.Clear();
                _checkDependenciesCallCount = 0;
                _defaultInstanceReadCount = 0;
                _logLevel = LogLevel.Info;
                _defaultInstance = null;
                _checkDependenciesHandler = null;
                _getInstanceHandler = null;
                _createWithOptionsHandler = null;
                _createNamedHandler = null;
            }
        }

        internal static void SetLogLevel(LogLevel value)
        {
            lock (_gate)
            {
                _logLevel = value;
                _logLevelSetHistory.Add(value);
            }
        }

        internal static FirebaseApp? GetDefaultInstance()
        {
            lock (_gate)
            {
                _defaultInstanceReadCount++;
                return _defaultInstance;
            }
        }

        internal static Task<DependencyStatus> InvokeCheckAndFixDependenciesAsync()
        {
            Func<Task<DependencyStatus>>? handler;
            lock (_gate)
            {
                _checkDependenciesCallCount++;
                handler = _checkDependenciesHandler;
            }

            return handler is not null ? handler() : Task.FromResult(DependencyStatus.Available);
        }

        internal static FirebaseApp? InvokeGetInstance(string name)
        {
            Func<string, FirebaseApp?>? handler;
            lock (_gate)
            {
                _getInstanceCalls.Add(name);
                handler = _getInstanceHandler;
                if (handler is null)
                {
                    return _namedInstances.TryGetValue(name, out var existing) ? existing : null;
                }
            }

            return handler(name);
        }

        internal static FirebaseApp? InvokeCreate(AppOptions options)
        {
            Func<AppOptions, FirebaseApp?>? handler;
            lock (_gate)
            {
                _createWithOptionsCalls.Add(options);
                handler = _createWithOptionsHandler;
                if (handler is null)
                {
                    var created = new FirebaseApp("[DEFAULT]", options);
                    _defaultInstance = created;
                    return created;
                }
            }

            return handler(options);
        }

        internal static FirebaseApp? InvokeCreate(AppOptions options, string name)
        {
            Func<AppOptions, string, FirebaseApp?>? handler;
            lock (_gate)
            {
                _createNamedCalls.Add((options, name));
                handler = _createNamedHandler;
                if (handler is null)
                {
                    var created = new FirebaseApp(name, options);
                    _namedInstances[name] = created;
                    return created;
                }
            }

            return handler(options, name);
        }
    }
}
