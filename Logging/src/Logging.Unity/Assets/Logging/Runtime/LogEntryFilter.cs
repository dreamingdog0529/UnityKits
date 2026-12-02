#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public static class LogEntryFilter
    {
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
