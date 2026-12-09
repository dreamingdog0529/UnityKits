using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UnityKits.Debug.Signals;

namespace UnityKits.Logging.Debug
{
    /// <summary>
    /// <see cref="LogLevelFilter"/> および <see cref="LogBuffer"/> を <see cref="SignalHost"/> へ接続する拡張メソッド群。
    /// </summary>
    public static class LoggingDebugExtensions
    {
        /// <summary>
        /// スナップショットに含める直近ログ件数の既定値。
        /// </summary>
        public const int DefaultMaxRecentEntries = 50;

        /// <summary>
        /// デバッグセクション名の既定値。
        /// </summary>
        public const string DefaultSectionName = "logging";

        /// <summary>
        /// デバッグコントロール接頭辞の既定値。
        /// </summary>
        public const string DefaultControlPrefix = "logging";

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

        /// <summary>
        /// <see cref="LogLevelFilter"/>（および任意の <see cref="LogBuffer"/>）を <see cref="SignalHost"/> へ登録します。
        /// </summary>
        /// <param name="filter">公開するログレベルフィルタ。</param>
        /// <param name="host">登録先の <see cref="SignalHost"/>。</param>
        /// <param name="buffer">あわせて公開する任意の <see cref="LogBuffer"/>。</param>
        /// <param name="maxRecentEntries">スナップショットに含める直近ログの最大件数。</param>
        /// <param name="sectionName">登録するデバッグセクション名。</param>
        /// <param name="controlPrefix">登録するデバッグコントロールの接頭辞。</param>
        /// <returns>登録を解除するための <see cref="IDisposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="filter"/>、<paramref name="host"/>、<paramref name="sectionName"/>、または <paramref name="controlPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRecentEntries"/> が負数の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="sectionName"/> または <paramref name="controlPrefix"/> が空または空白のみの場合。</exception>
        public static IDisposable BindDebug(
            this LogLevelFilter filter,
            SignalHost host,
            LogBuffer? buffer = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix
        )
        {
            if (filter is null)
            {
                throw new ArgumentNullException(nameof(filter));
            }

            return BindDebug(host, filter, buffer, maxRecentEntries, sectionName, controlPrefix);
        }

        /// <summary>
        /// <see cref="LogBuffer"/>（および任意の <see cref="LogLevelFilter"/>）を <see cref="SignalHost"/> へ登録します。
        /// </summary>
        /// <param name="buffer">公開するログバッファ。</param>
        /// <param name="host">登録先の <see cref="SignalHost"/>。</param>
        /// <param name="filter">あわせて公開する任意の <see cref="LogLevelFilter"/>。</param>
        /// <param name="maxRecentEntries">スナップショットに含める直近ログの最大件数。</param>
        /// <param name="sectionName">登録するデバッグセクション名。</param>
        /// <param name="controlPrefix">登録するデバッグコントロールの接頭辞。</param>
        /// <returns>登録を解除するための <see cref="IDisposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="buffer"/>、<paramref name="host"/>、<paramref name="sectionName"/>、または <paramref name="controlPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRecentEntries"/> が負数の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="sectionName"/> または <paramref name="controlPrefix"/> が空または空白のみの場合。</exception>
        public static IDisposable BindDebug(
            this LogBuffer buffer,
            SignalHost host,
            LogLevelFilter? filter = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix
        )
        {
            if (buffer is null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            return BindDebug(host, filter, buffer, maxRecentEntries, sectionName, controlPrefix);
        }

        /// <summary>
        /// <see cref="LogLevelFilter"/> と <see cref="LogBuffer"/> のいずれかまたは両方を <see cref="SignalHost"/> へ登録します。
        /// </summary>
        /// <param name="host">登録先の <see cref="SignalHost"/>。</param>
        /// <param name="filter">公開する任意の <see cref="LogLevelFilter"/>。</param>
        /// <param name="buffer">公開する任意の <see cref="LogBuffer"/>。</param>
        /// <param name="maxRecentEntries">スナップショットに含める直近ログの最大件数。</param>
        /// <param name="sectionName">登録するデバッグセクション名。</param>
        /// <param name="controlPrefix">登録するデバッグコントロールの接頭辞。</param>
        /// <returns>登録を解除するための <see cref="IDisposable"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="host"/>、<paramref name="sectionName"/>、または <paramref name="controlPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxRecentEntries"/> が負数の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="filter"/> と <paramref name="buffer"/> が両方 <see langword="null"/>、または <paramref name="sectionName"/> / <paramref name="controlPrefix"/> が空または空白のみの場合。</exception>
        public static IDisposable BindDebug(
            SignalHost host,
            LogLevelFilter? filter = null,
            LogBuffer? buffer = null,
            int maxRecentEntries = DefaultMaxRecentEntries,
            string sectionName = DefaultSectionName,
            string controlPrefix = DefaultControlPrefix
        )
        {
            if (host is null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            if (filter is null && buffer is null)
            {
                throw new ArgumentException("At least one of filter or buffer must be provided.", nameof(filter));
            }

            if (maxRecentEntries < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRecentEntries),
                    maxRecentEntries,
                    "maxRecentEntries must be non-negative."
                );
            }

            if (sectionName is null)
            {
                throw new ArgumentNullException(nameof(sectionName));
            }

            if (string.IsNullOrWhiteSpace(sectionName))
            {
                throw new ArgumentException("Section name must not be empty or white space.", nameof(sectionName));
            }

            if (controlPrefix is null)
            {
                throw new ArgumentNullException(nameof(controlPrefix));
            }

            if (string.IsNullOrWhiteSpace(controlPrefix))
            {
                throw new ArgumentException("Control prefix must not be empty or white space.", nameof(controlPrefix));
            }

            var controls = new List<ISignalNode>();
            if (filter is not null)
            {
                controls.Add(
                    SignalNode.Select(
                        $"{controlPrefix}.minimumLevel",
                        _logLevelNames,
                        () => GetLogLevelName(filter.MinimumLevel),
                        v =>
                        {
                            var index = Array.IndexOf(_logLevelNames, v);
                            if (index >= 0)
                            {
                                filter.MinimumLevel = (LogLevel)index;
                            }
                        },
                        label: "Minimum Log Level"
                    )
                );
                controls.Add(
                    SignalNode.Button(
                        $"{controlPrefix}.clearCategoryOverrides",
                        () => filter.ClearCategoryLevels(),
                        label: "Clear Category Overrides"
                    )
                );
            }

            if (buffer is not null)
            {
                controls.Add(
                    SignalNode.Button(
                        $"{controlPrefix}.buffer.clear",
                        () => buffer.Clear(),
                        label: "Clear Log Buffer",
                        isEnabled: () => buffer.Count > 0
                    )
                );
            }

            return host.Register(new LoggingDebugSection(filter, buffer, maxRecentEntries, sectionName), controls);
        }

        private static string GetLogLevelName(LogLevel level)
        {
            var index = (int)level;
            if ((uint)index < (uint)_logLevelNames.Length)
            {
                return _logLevelNames[index];
            }

            return index.ToString(CultureInfo.InvariantCulture);
        }

        private sealed class LoggingDebugSection : ISignalSection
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
                var initialCapacity = 512 + Math.Min(_maxRecentEntries, 256) * 192;
                using var stream = new MemoryStream(initialCapacity);
                using (var writer = new Utf8JsonWriter(stream))
                {
                    writer.WriteStartObject();

                    if (_filter is not null)
                    {
                        writer.WriteString("minimumLevel", GetLogLevelName(_filter.MinimumLevel));
                        writer.WritePropertyName("categoryOverrides");
                        writer.WriteStartObject();
                        var categoryLevels = _filter.GetCategoryLevels();
                        foreach (var pair in categoryLevels)
                        {
                            writer.WriteString(pair.Key, GetLogLevelName(pair.Value));
                        }

                        writer.WriteEndObject();
                    }
                    else
                    {
                        writer.WriteNull("minimumLevel");
                        writer.WriteNull("categoryOverrides");
                    }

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
                            else if (level >= LogLevel.Error && level < LogLevel.None)
                            {
                                errorCount++;
                            }
                        }

                        var take = Math.Min(all.Count, _maxRecentEntries);
                        var start = all.Count - take;

                        writer.WritePropertyName("buffer");
                        writer.WriteStartObject();
                        writer.WriteNumber("count", all.Count);
                        writer.WriteNumber("capacity", _buffer.Capacity);
                        writer.WriteNumber("warningCount", warningCount);
                        writer.WriteNumber("errorCount", errorCount);
                        writer.WritePropertyName("recentEntries");
                        writer.WriteStartArray();
                        for (var i = 0; i < take; i++)
                        {
                            var entry = all[start + i];
                            writer.WriteStartObject();
                            writer.WriteString("timestamp", entry.Timestamp);
                            writer.WriteString("level", GetLogLevelName(entry.Level));
                            writer.WriteString("category", entry.Category);
                            writer.WriteString("message", entry.Message);
                            writer.WriteNumber("eventId", entry.EventId.Id);
                            if (entry.Exception is not null)
                            {
                                writer.WriteString("exception", FormatExceptionSafely(entry.Exception));
                            }
                            else
                            {
                                writer.WriteNull("exception");
                            }

                            writer.WriteEndObject();
                        }

                        writer.WriteEndArray();
                        writer.WriteEndObject();
                    }
                    else
                    {
                        writer.WriteNull("buffer");
                    }

                    writer.WriteEndObject();
                    writer.Flush();
                }

                stream.Position = 0;
                using var document = JsonDocument.Parse(stream);
                return document.RootElement.Clone();
            }

            private static string FormatExceptionSafely(Exception exception)
            {
                try
                {
                    return exception.ToString();
                }
                catch (Exception)
                {
                    return exception.GetType().FullName ?? exception.GetType().Name;
                }
            }
        }
    }
}
