#nullable enable
using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary><see cref="LogBuffer"/> へログを蓄積するプロバイダ</summary>
    public sealed class LogBufferProvider : ILoggerProvider
    {
        private readonly LogBuffer _buffer;

        public LogBufferProvider(LogBuffer buffer)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            _buffer = buffer;
        }

        public ILogger CreateLogger(string categoryName) => new BufferLogger(_buffer, categoryName);

        public void Dispose() { }

        private sealed class BufferLogger : ILogger
        {
            private readonly LogBuffer _buffer;
            private readonly string _category;

            public BufferLogger(LogBuffer buffer, string category)
            {
                _buffer = buffer;
                _category = category;
            }

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (!IsEnabled(logLevel))
                    return;

                var message = formatter != null ? formatter(state, exception) : string.Empty;
                if (message.Length == 0 && exception == null)
                    return;

                _buffer.Add(new LogEntry(DateTimeOffset.Now, logLevel, _category, message, exception?.ToString()));
            }

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
