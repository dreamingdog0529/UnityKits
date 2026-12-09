using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>
    /// <see cref="LogBuffer"/> に保持される 1 件分のログエントリを表します。
    /// </summary>
    public readonly struct LogEntry : IEquatable<LogEntry>
    {
        private readonly string? _category;
        private readonly string? _message;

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
            _category = category ?? string.Empty;
            _message = message ?? string.Empty;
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
        /// ロガーカテゴリ名を取得します。既定値インスタンスであっても <see langword="null"/> にならず空文字列を返します。
        /// </summary>
        public string Category => _category ?? string.Empty;

        /// <summary>
        /// フォーマット済みログメッセージを取得します。既定値インスタンスであっても <see langword="null"/> にならず空文字列を返します。
        /// </summary>
        public string Message => _message ?? string.Empty;

        /// <summary>
        /// 関連付けられた例外を取得します。存在しない場合は <see langword="null"/> です。
        /// </summary>
        public Exception? Exception { get; }

        /// <summary>
        /// ログイベント識別子を取得します。
        /// </summary>
        public EventId EventId { get; }

        /// <summary>
        /// 別の <see cref="LogEntry"/> インスタンスと値が等しいかどうかを判定します。
        /// </summary>
        /// <param name="other">比較対象の <see cref="LogEntry"/>。</param>
        /// <returns>すべてのフィールドが等しい場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public bool Equals(LogEntry other) =>
            Timestamp.Equals(other.Timestamp)
            && Level == other.Level
            && string.Equals(Category, other.Category, StringComparison.Ordinal)
            && string.Equals(Message, other.Message, StringComparison.Ordinal)
            && EqualityComparer<Exception?>.Default.Equals(Exception, other.Exception)
            && EventId.Equals(other.EventId);

        /// <summary>
        /// 指定したオブジェクトと現在の <see cref="LogEntry"/> が等しいかどうかを判定します。
        /// </summary>
        /// <param name="obj">比較対象のオブジェクト。</param>
        /// <returns>等しい場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public override bool Equals(object? obj) => obj is LogEntry other && Equals(other);

        /// <summary>
        /// 現在の <see cref="LogEntry"/> のハッシュコードを返します。
        /// </summary>
        /// <returns>ハッシュコード。</returns>
        public override int GetHashCode()
        {
            unchecked
            {
                var hash = 17;
                hash = (hash * 31) + Timestamp.GetHashCode();
                hash = (hash * 31) + (int)Level;
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Category);
                hash = (hash * 31) + StringComparer.Ordinal.GetHashCode(Message);
                hash = (hash * 31) + (Exception is not null ? Exception.GetHashCode() : 0);
                hash = (hash * 31) + EventId.GetHashCode();
                return hash;
            }
        }

        /// <summary>
        /// 2 つの <see cref="LogEntry"/> が等しいかどうかを判定します。
        /// </summary>
        /// <param name="left">左辺の <see cref="LogEntry"/>。</param>
        /// <param name="right">右辺の <see cref="LogEntry"/>。</param>
        /// <returns>等しい場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public static bool operator ==(LogEntry left, LogEntry right) => left.Equals(right);

        /// <summary>
        /// 2 つの <see cref="LogEntry"/> が等しくないかどうかを判定します。
        /// </summary>
        /// <param name="left">左辺の <see cref="LogEntry"/>。</param>
        /// <param name="right">右辺の <see cref="LogEntry"/>。</param>
        /// <returns>等しくない場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public static bool operator !=(LogEntry left, LogEntry right) => !left.Equals(right);
    }
}
