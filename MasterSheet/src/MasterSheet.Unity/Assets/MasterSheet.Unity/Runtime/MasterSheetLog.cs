#nullable enable
using System;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MasterSheet.Unity
{
    /// <summary>
    /// MasterSheet 全体のロガーの差し替え点。既定は <see cref="NullLogger.Instance"/> で何も出力しない。
    /// 出力したいホストは <see cref="Configure"/> で <see cref="ILoggerFactory"/> を渡すか、
    /// <see cref="Current"/> に <see cref="ILogger"/> を直接設定する。
    /// </summary>
    public static class MasterSheetLog
    {
        private static readonly Action<ILogger, string, Exception?> _infoMessage = LoggerMessage.Define<string>(LogLevel.Information, new EventId(1, "Info"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _warningMessage = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(2, "Warning"), "{Message}");
        private static readonly Action<ILogger, string, Exception?> _errorMessage = LoggerMessage.Define<string>(LogLevel.Error, new EventId(3, "Error"), "{Message}");

        private static ILogger _current = NullLogger.Instance;

        public static ILogger Current
        {
            get => _current;
            set => _current = value ?? throw new ArgumentNullException(nameof(value));
        }

        /// <summary>ホストの <see cref="ILoggerFactory"/> からカテゴリ「MasterSheet.Unity」のロガーを作って差し替える。null なら無出力に戻す。</summary>
        public static void Configure(ILoggerFactory? loggerFactory) => _current = loggerFactory?.CreateLogger("MasterSheet.Unity") ?? NullLogger.Instance;

        public static void Info(string message) => _infoMessage(_current, message, null);

        public static void Warning(string message) => _warningMessage(_current, message, null);

        public static void Error(string message) => _errorMessage(_current, message, null);

        public static void LogException(Exception exception)
        {
            if (exception == null)
            {
                throw new ArgumentNullException(nameof(exception));
            }

            _errorMessage(_current, exception.Message, exception);
        }
    }
}
