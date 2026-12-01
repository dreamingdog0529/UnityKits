#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>ビューア表示向けにログエントリを絞り込む判定</summary>
    public static class LogEntryFilter
    {
        /// <summary>
        /// 絞り込み条件に合うかどうか。categoryPrefix が空ならカテゴリで絞らない（接頭辞一致）。
        /// keyword が空ならキーワードで絞らない（メッセージへの部分一致、大文字小文字を区別しない）。
        /// </summary>
        public static bool Matches(LogEntry entry, LogLevel minimumLevel, string? categoryPrefix, string? keyword)
        {
            if (entry.Level < minimumLevel)
                return false;

            if (!string.IsNullOrEmpty(categoryPrefix) && !entry.Category.StartsWith(categoryPrefix, StringComparison.Ordinal))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(keyword) && entry.Message.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            return true;
        }

        /// <summary>絞り込み条件に合うエントリだけを順序を保って返す</summary>
        public static IReadOnlyList<LogEntry> Apply(IEnumerable<LogEntry> entries, LogLevel minimumLevel, string? categoryPrefix, string? keyword)
        {
            var result = new List<LogEntry>();
            foreach (var entry in entries)
            {
                if (Matches(entry, minimumLevel, categoryPrefix, keyword))
                    result.Add(entry);
            }

            return result;
        }
    }
}
