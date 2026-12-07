using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    internal sealed class LogBufferProvider : ILoggerProvider
    {
        private readonly LogBuffer _buffer;
        private readonly TimeProvider _timeProvider;

        public LogBufferProvider(LogBuffer buffer, TimeProvider? timeProvider = null)
        {
            _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public ILogger CreateLogger(string categoryName) => new BufferLogger(_buffer, _timeProvider, categoryName);

        // LogBuffer の所有権は呼び出し元にあるためここでは破棄しない
        public void Dispose() { }

        private sealed class BufferLogger : ILogger
        {
            private readonly LogBuffer _buffer;
            private readonly TimeProvider _timeProvider;
            private readonly string _category;

            public BufferLogger(LogBuffer buffer, TimeProvider timeProvider, string category)
            {
                _buffer = buffer;
                _timeProvider = timeProvider;
                _category = category;
            }

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            // レベルとカテゴリの判定は MEL のフィルタパイプラインへ一元化するためここでは重複検査しない
            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (!IsEnabled(logLevel))
                {
                    return;
                }

                var message = formatter is not null ? formatter(state, exception) ?? string.Empty : string.Empty;
                if (message.Length == 0 && exception is null)
                {
                    return;
                }

                _buffer.Add(
                    new LogEntry(_timeProvider.GetLocalNow(), logLevel, _category, message, exception, eventId)
                );
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
