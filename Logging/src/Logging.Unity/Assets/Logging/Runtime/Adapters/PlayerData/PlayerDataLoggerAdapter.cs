#nullable enable
using System;
using Microsoft.Extensions.Logging;
using PlayerData.Unity;

namespace UnityKits.Logging.Adapters
{
    /// <summary>
    /// PlayerData のロガー受け口（<see cref="IPlayerDataLogger"/>）を Microsoft.Extensions.Logging へ
    /// 橋渡しする実装。カテゴリは受け口の差し替え点（PlayerDataLog）の型名で作る。
    /// </summary>
    public sealed class PlayerDataLoggerAdapter : IPlayerDataLogger
    {
        private static readonly Action<ILogger, string, Exception?> _infoMessage = LoggerMessage.Define<string>(LogLevel.Information, new EventId(1, "Info"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _warningMessage = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(2, "Warning"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _errorMessage = LoggerMessage.Define<string>(LogLevel.Error, new EventId(3, "Error"), "{Message}");

        private readonly ILogger _logger;

        public PlayerDataLoggerAdapter(ILogger logger)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public static PlayerDataLoggerAdapter Create(ILoggerFactory loggerFactory)
        {
            if (loggerFactory is null)
                throw new ArgumentNullException(nameof(loggerFactory));

            return new PlayerDataLoggerAdapter(loggerFactory.CreateLogger(typeof(PlayerDataLog).FullName!));
        }

        public void Info(string message) => _infoMessage(_logger, message, null);

        public void Warning(string message) => _warningMessage(_logger, message, null);

        public void Error(string message) => _errorMessage(_logger, message, null);

        public void LogException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            _errorMessage(_logger, exception.Message, exception);
        }
    }
}
