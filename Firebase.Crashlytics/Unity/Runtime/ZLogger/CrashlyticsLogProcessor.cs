using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace UnityKits.Firebase.Crashlytics.ZLogger
{
    public sealed class CrashlyticsLogProcessor : IAsyncLogProcessor
    {
        private readonly ICrashReporter _reporter;

        public CrashlyticsLogProcessor(ICrashReporter reporter)
        {
            _reporter = reporter ?? throw new ArgumentNullException(nameof(reporter));
        }

        public void Post(IZLoggerEntry log)
        {
            try
            {
                var logInfo = log.LogInfo;
                if (logInfo.Exception != null)
                    _reporter.RecordException(logInfo.Exception);
                if (logInfo.LogLevel >= LogLevel.Warning)
                    _reporter.Log(log.ToString());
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
