using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public readonly struct LogEntry
    {
        public LogEntry(
            DateTimeOffset timestamp,
            LogLevel level,
            string category,
            string message,
            Exception? exception = null,
            EventId eventId = default
        )
        {
            Timestamp = timestamp;
            Level = level;
            Category = category ?? string.Empty;
            Message = message ?? string.Empty;
            Exception = exception;
            EventId = eventId;
        }

        public DateTimeOffset Timestamp { get; }

        public LogLevel Level { get; }

        public string Category { get; }

        public string Message { get; }

        public Exception? Exception { get; }

        public EventId EventId { get; }
    }
}
