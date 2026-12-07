using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UnityKits.Debug;

namespace UnityKits.Logging.Debug
{
    public static class LoggingDebugExtensions
    {
        public const int DefaultMaxRecentEntries = 50;

        private static readonly string[] _logLevelNames =
        {
            nameof(LogLevel.Trace),
            nameof(LogLevel.Debug),
            nameof(LogLevel.Information),
            nameof(LogLevel.Warning),
            nameof(LogLevel.Error),
            nameof(LogLevel.Critical),
            nameof(LogLevel.None),
        };

        public static IDisposable BindDebug(
            this LogLevelFilter filter,
            DebugHub hub,
            LogBuffer? buffer = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = "logging",
            string controlPrefix = "logging"
        )
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return BindDebug(hub, filter, buffer, maxRecentEntries, sectionName, controlPrefix);
        }

        public static IDisposable BindDebug(
            this LogBuffer buffer,
            DebugHub hub,
            LogLevelFilter? filter = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = "logging",
            string controlPrefix = "logging"
        )
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return BindDebug(hub, filter, buffer, maxRecentEntries, sectionName, controlPrefix);
        }

        public static IDisposable BindDebug(
            DebugHub hub,
            LogLevelFilter? filter = null,
            LogBuffer? buffer = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = "logging",
            string controlPrefix = "logging"
        )
        {
            if (hub is null)
            {
                throw new ArgumentNullException(nameof(hub));
            }

            if (filter is null && buffer is null)
            {
                throw new ArgumentException("At least one of filter or buffer must be provided.");
            }

            if (maxRecentEntries < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRecentEntries),
                    maxRecentEntries,
                    "maxRecentEntries must be non-negative."
                );
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));
            }

            var controls = new List<DebugControl>();
            if (filter is not null)
            {
                controls.Add(
                    new DebugSelect(
                        $"{controlPrefix}.minimumLevel",
                        _logLevelNames,
                        () => filter.MinimumLevel.ToString(),
                        v =>
                        {
                            if (Enum.TryParse<LogLevel>(v, ignoreCase: false, out var parsed))
                            {
                                filter.SetMinimumLevel(parsed);
                            }
                        },
                        label: "Minimum Log Level"
                    )
                );
                controls.Add(
                    new DebugButton(
                        $"{controlPrefix}.clearCategoryOverrides",
                        () => filter.ClearCategoryLevels(),
                        label: "Clear Category Overrides"
                    )
                );
            }

            if (buffer is not null)
            {
                controls.Add(
                    new DebugButton(
                        $"{controlPrefix}.buffer.clear",
                        () => buffer.Clear(),
                        label: "Clear Log Buffer",
                        isInteractable: () => buffer.Count > 0
                    )
                );
            }

            return hub.Register(new LoggingDebugSection(filter, buffer, maxRecentEntries, sectionName), controls);
        }

        private sealed class LoggingDebugSection : IDebugSection
        {
            private readonly LogLevelFilter? _filter;
            private readonly LogBuffer? _buffer;
            private readonly int _maxRecentEntries;

            public LoggingDebugSection(LogLevelFilter? filter, LogBuffer? buffer, int maxRecentEntries, string name)
            {
                _filter = filter;
                _buffer = buffer;
                _maxRecentEntries = maxRecentEntries;
                Name = name;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot()
            {
                string? minimumLevel = _filter?.MinimumLevel.ToString();
                Dictionary<string, string>? categoryOverrides = null;
                if (_filter is not null)
                {
                    var raw = _filter.GetCategoryLevels();
                    categoryOverrides = new Dictionary<string, string>(raw.Count, StringComparer.Ordinal);
                    foreach (var pair in raw)
                    {
                        categoryOverrides[pair.Key] = pair.Value.ToString();
                    }
                }

                object? bufferSnapshot = null;
                if (_buffer is not null)
                {
                    var all = _buffer.GetSnapshot();
                    var warningCount = 0;
                    var errorCount = 0;
                    for (var i = 0; i < all.Count; i++)
                    {
                        var level = all[i].Level;
                        if (level == LogLevel.Warning)
                        {
                            warningCount++;
                        }
                        else if (level >= LogLevel.Error && level != LogLevel.None)
                        {
                            errorCount++;
                        }
                    }

                    var take = Math.Min(all.Count, _maxRecentEntries);
                    var start = all.Count - take;
                    var recent = new object[take];
                    for (var i = 0; i < take; i++)
                    {
                        var entry = all[start + i];
                        recent[i] = new
                        {
                            timestamp = entry.Timestamp,
                            level = entry.Level.ToString(),
                            category = entry.Category,
                            message = entry.Message,
                            eventId = entry.EventId.Id,
                            exception = entry.Exception?.ToString(),
                        };
                    }

                    bufferSnapshot = new
                    {
                        count = all.Count,
                        capacity = _buffer.Capacity,
                        warningCount,
                        errorCount,
                        recentEntries = recent,
                    };
                }

                return JsonSerializer.SerializeToElement(
                    new
                    {
                        minimumLevel,
                        categoryOverrides,
                        buffer = bufferSnapshot,
                    }
                );
            }
        }
    }
}
