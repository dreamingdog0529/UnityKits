using System;
using Microsoft.Extensions.Logging;

namespace EaseChain.Logging
{
    /// <summary>
    /// <see cref="IEaseChainLogger"/> を Microsoft.Extensions.Logging へ橋渡しする実装。
    /// コアは依存ゼロを保つため、このブリッジは連携側のパッケージに置く。
    /// </summary>
    public sealed class MelEaseChainLogger : IEaseChainLogger
    {
        private static readonly Action<ILogger, string, Exception?> _infoMessage = LoggerMessage.Define<string>(LogLevel.Information, new EventId(1, "Info"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _warningMessage = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(2, "Warning"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _errorMessage = LoggerMessage.Define<string>(LogLevel.Error, new EventId(3, "Error"), "{Message}");

        private readonly ILogger _logger;

        public MelEaseChainLogger(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        /// <summary>カテゴリをロガーの差し替え点の型名にして生成する</summary>
        public static MelEaseChainLogger Create(ILoggerFactory loggerFactory)
        {
            if (loggerFactory == null)
                throw new ArgumentNullException(nameof(loggerFactory));

            return new MelEaseChainLogger(loggerFactory.CreateLogger(typeof(EaseChainLog).FullName!));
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
