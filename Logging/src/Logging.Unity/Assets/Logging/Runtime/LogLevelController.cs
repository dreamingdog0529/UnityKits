#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    public sealed class LogLevelController : IDisposable
    {
        private readonly ReactiveProperty<LogLevel> _minimumLevel;
        private readonly Dictionary<string, LogLevel> _categoryMinimumLevels = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        public LogLevelController(LogLevel minimumLevel = LogLevel.Trace)
        {
            _minimumLevel = new ReactiveProperty<LogLevel>(minimumLevel);
        }

        public ReadOnlyReactiveProperty<LogLevel> MinimumLevel => _minimumLevel;

        public void SetMinimumLevel(LogLevel level) => _minimumLevel.Value = level;

        public void SetCategoryMinimumLevel(string categoryPrefix, LogLevel? level)
        {
            if (categoryPrefix is null)
                throw new ArgumentNullException(nameof(categoryPrefix));

            lock (_gate)
            {
                if (level.HasValue)
                {
                    _categoryMinimumLevels[categoryPrefix] = level.Value;
                }
                else
                {
                    _categoryMinimumLevels.Remove(categoryPrefix);
                }
            }
        }

        public LogLevel GetEffectiveMinimumLevel(string category)
        {
            var result = _minimumLevel.CurrentValue;
            var bestLength = -1;

            lock (_gate)
            {
                foreach (var pair in _categoryMinimumLevels)
                {
                    if (pair.Key.Length > bestLength && category.StartsWith(pair.Key, StringComparison.Ordinal))
                    {
                        bestLength = pair.Key.Length;
                        result = pair.Value;
                    }
                }
            }

            return result;
        }

        public bool IsEnabled(string category, LogLevel level) => level != LogLevel.None && level >= GetEffectiveMinimumLevel(category ?? string.Empty);

        public void Dispose() => _minimumLevel.Dispose();
    }
}
