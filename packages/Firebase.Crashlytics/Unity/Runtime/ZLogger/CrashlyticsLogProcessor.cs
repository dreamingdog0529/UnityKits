using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace UnityKits.Firebase.Crashlytics.ZLogger
{
    public sealed class CrashlyticsLogProcessor : IAsyncLogProcessor
    {
        private readonly ICrashReporter _reporter;
        private readonly LogLevel _minimumLogLevel;

        public CrashlyticsLogProcessor(ICrashReporter reporter, LogLevel minimumLogLevel = LogLevel.Warning)
        {
            _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
            _minimumLogLevel = minimumLogLevel;
        }

        public void Post(IZLoggerEntry log)
        {
            if (log is null)
                throw new ArgumentNullException(nameof(log));

            try
            {
                if (_minimumLogLevel == LogLevel.None || _reporter is NullCrashReporter)
                    return;

                var logInfo = log.LogInfo;
                if (logInfo.LogLevel < _minimumLogLevel)
                    return;

                if (logInfo.Exception is not null)
                    _reporter.RecordException(logInfo.Exception);

                _reporter.Log(log.ToString() ?? string.Empty);
            }
            catch (Exception)
            {
                // クラッシュレポーター側の異常で呼び出し元のロギング処理を止めない
            }
            finally
            {
                log.Return();
            }
        }

        public ValueTask DisposeAsync()
        {
            return default;
        }
    }
}
