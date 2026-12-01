using System;
using Microsoft.Extensions.Logging;
using SignalRouter.Kernel;

namespace SignalRouter.LoggingBridge
{
    /// <summary>
    /// <see cref="IKernelLogger"/> を Microsoft.Extensions.Logging へ橋渡しする実装。
    /// カーネル本体は BCL のみに依存するため、このブリッジはアダプタ層に置く。
    /// </summary>
    public sealed class MelKernelLogger : IKernelLogger
    {
        private static readonly Action<ILogger, string, Exception?> _infoMessage = LoggerMessage.Define<string>(LogLevel.Information, new EventId(1, "Info"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _warningMessage = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(2, "Warning"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _errorMessage = LoggerMessage.Define<string>(LogLevel.Error, new EventId(3, "Error"), "{Message}");

        private readonly ILogger _logger;

        public MelKernelLogger(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>カテゴリをカーネルの実行時型名にして生成する</summary>
        public static MelKernelLogger Create(ILoggerFactory loggerFactory)
        {
            if (loggerFactory == null)
                throw new ArgumentNullException(nameof(loggerFactory));

            return new MelKernelLogger(loggerFactory.CreateLogger<KernelRuntime>());
        }

        public void Info(string message) => _infoMessage(_logger, message, null);

        public void Warning(string message) => _warningMessage(_logger, message, null);

        public void Error(string message) => _errorMessage(_logger, message, null);

        public void LogException(Exception exception)
        {
            if (exception == null)
                throw new ArgumentNullException(nameof(exception));

            _errorMessage(_logger, exception.Message, exception);
        }
    }
}
