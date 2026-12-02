#nullable enable
using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public readonly struct LogEntry
    {
        public LogEntry(DateTimeOffset timestamp, LogLevel level, string category, string message, string? exceptionText)
        {
            Timestamp = timestamp;
            Level = level;
            Category = category;
            Message = message;
            ExceptionText = exceptionText;
        }

        public DateTimeOffset Timestamp { get; }

        public LogLevel Level { get; }

        public string Category { get; }

        public string Message { get; }

        public string? ExceptionText { get; }
    }
}
