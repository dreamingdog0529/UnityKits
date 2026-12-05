using System;
using UnityEngine;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class UnityLogForwarder : IDisposable
    {
        [ThreadStatic]
        private static bool _isForwarding;

        private readonly ICrashReporter _reporter;
        private bool _disposed;

        public UnityLogForwarder(ICrashReporter reporter)
        {
            _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
            Application.logMessageReceivedThreaded += OnLogMessageReceived;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Application.logMessageReceivedThreaded -= OnLogMessageReceived;
        }

        private void OnLogMessageReceived(string condition, string stackTrace, LogType type)
        {
            // 転送先がログを出す実装だと、転送が自分自身を拾い続けて止まらなくなるため、転送中の呼び出しは拾わない
            if (_isForwarding)
                return;

            _isForwarding = true;
            try
            {
                _reporter.Log(condition);
                if (!string.IsNullOrEmpty(stackTrace) && type is LogType.Error or LogType.Exception or LogType.Assert)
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
    }
}
