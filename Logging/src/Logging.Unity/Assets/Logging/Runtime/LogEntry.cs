#nullable enable
using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>ログバッファに蓄積される1件のログ</summary>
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

        /// <summary>カテゴリ（通常はロガーを作った型の完全名）</summary>
        public string Category { get; }

        public string Message { get; }

        /// <summary>例外の文字列表現。例外が無い場合は null</summary>
        public string? ExceptionText { get; }
    }
}
