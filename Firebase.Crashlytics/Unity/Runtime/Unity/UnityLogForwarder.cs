using System;
using System.Threading;
using UnityEngine;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class UnityLogForwarder : IDisposable
    {
        [ThreadStatic]
        private static bool _isForwarding;

        private readonly ICrashReporter _reporter;
        private readonly bool _includeInfoLogs;
        private readonly bool _includeWarnings;
        private readonly bool _includeStackTraceOnErrors;
        private int _disposed;

        public UnityLogForwarder(ICrashReporter reporter, UnityLogForwarderOptions? options = null)
        {
            _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
            var resolvedOptions = options ?? new UnityLogForwarderOptions();
            _includeInfoLogs = resolvedOptions.IncludeInfoLogs;
            _includeWarnings = resolvedOptions.IncludeWarnings;
            _includeStackTraceOnErrors = resolvedOptions.IncludeStackTraceOnErrors;
            Application.logMessageReceivedThreaded += OnLogMessageReceived;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            Application.logMessageReceivedThreaded -= OnLogMessageReceived;
        }

        private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            // 転送先がログを出す実装だと、転送が自分自身を拾い続けて止まらなくなるため、転送中の呼び出しは拾わない
            if (_isForwarding || !ShouldForward(type))
                return;

            _isForwarding = true;
            try
            {
                _reporter.Log(condition ?? string.Empty);
                if (
                    _includeStackTraceOnErrors
                    && !string.IsNullOrEmpty(stackTrace)
                    && type is LogType.Error or LogType.Exception or LogType.Assert
                )
                    _reporter.Log(stackTrace);
            }
            catch (Exception)
            {
                // 転送の失敗でアプリを止めない。ここでログを出すと再帰するため握り潰す
            }
            finally
            {
                _isForwarding = false;
            }
        }

        private bool ShouldForward(LogType type) =>
            type switch
            {
                LogType.Log => _includeInfoLogs,
                LogType.Warning => _includeWarnings,
                _ => true,
            };
    }
}
