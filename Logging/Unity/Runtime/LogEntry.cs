using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>
    /// <see cref="LogBuffer"/> に保持される 1 件分のログエントリを表します。
    /// </summary>
    public readonly struct LogEntry
    {
        /// <summary>
        /// <see cref="LogEntry"/> の新しいインスタンスを初期化します。
        /// </summary>
        /// <param name="timestamp">ログ出力時刻。</param>
        /// <param name="level">ログレベル。</param>
        /// <param name="category">ロガーカテゴリ名。<see langword="null"/> の場合は空文字列に正規化されます。</param>
        /// <param name="message">フォーマット済みログメッセージ。<see langword="null"/> の場合は空文字列に正規化されます。</param>
        /// <param name="exception">関連付けられた例外。存在しない場合は <see langword="null"/>。</param>
        /// <param name="eventId">ログイベント識別子。</param>
        public LogEntry(
            DateTimeOffset timestamp,
            LogLevel level,
            string? category,
            string? message,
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

        /// <summary>
        /// ログが出力された日時を取得します。
        /// </summary>
        public DateTimeOffset Timestamp { get; }

        /// <summary>
        /// ログレベルを取得します。
        /// </summary>
        public LogLevel Level { get; }

        /// <summary>
        /// ロガーカテゴリ名を取得します。
        /// </summary>
        public string Category { get; }

        /// <summary>
        /// フォーマット済みログメッセージを取得します。
        /// </summary>
        public string Message { get; }

        /// <summary>
        /// 関連付けられた例外を取得します。存在しない場合は <see langword="null"/> です。
        /// </summary>
        public Exception? Exception { get; }

        /// <summary>
        /// ログイベント識別子を取得します。
        /// </summary>
        public EventId EventId { get; }
    }
}
