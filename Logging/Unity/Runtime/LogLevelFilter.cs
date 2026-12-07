using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public sealed class LogLevelFilter
    {
        private readonly Dictionary<string, LogLevel> _categoryMinimumLevels = new(StringComparer.Ordinal);
        private readonly object _gate = new();
        private LogLevel _minimumLevel;

        public LogLevelFilter(LogLevel minimumLevel = LogLevel.Trace)
        {
            _minimumLevel = minimumLevel;
        }

        public event Action? Changed;

        public event Action<LogLevel>? MinimumLevelChanged;

        public LogLevel MinimumLevel
        {
            get
            {
                lock (_gate)
                {
                    return _minimumLevel;
                }
            }
            set => SetMinimumLevel(value);
        }

        public LogLevelFilter SetMinimumLevel(LogLevel level)
        {
            lock (_gate)
            {
                if (_minimumLevel == level)
                {
                    return this;
                }

                _minimumLevel = level;
            }

            // 購読者の再入でデッドロックしないようロックの外で通知する
            MinimumLevelChanged?.Invoke(level);
            Changed?.Invoke();
            return this;
        }

        public LogLevelFilter SetCategoryLevel(string categoryPrefix, LogLevel level)
        {
            ValidateCategoryPrefix(categoryPrefix);

            lock (_gate)
            {
                if (_categoryMinimumLevels.TryGetValue(categoryPrefix, out var existing) && existing == level)
                {
                    return this;
                }

                _categoryMinimumLevels[categoryPrefix] = level;
            }

            Changed?.Invoke();
            return this;
        }

        public bool RemoveCategoryLevel(string categoryPrefix)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool removed;
            lock (_gate)
            {
                removed = _categoryMinimumLevels.Remove(categoryPrefix);
            }

            if (removed)
            {
                Changed?.Invoke();
            }

            return removed;
        }

        public LogLevelFilter ClearCategoryLevels()
        {
            lock (_gate)
            {
                if (_categoryMinimumLevels.Count == 0)
                {
                    return this;
                }

                _categoryMinimumLevels.Clear();
            }

            Changed?.Invoke();
            return this;
        }

        public IReadOnlyDictionary<string, LogLevel> GetCategoryLevels()
        {
            lock (_gate)
            {
                return new Dictionary<string, LogLevel>(_categoryMinimumLevels, StringComparer.Ordinal);
            }
        }

        public IDisposable PushMinimumLevel(LogLevel level)
        {
            LogLevel previous;
            var changed = false;
            lock (_gate)
            {
                previous = _minimumLevel;
                if (_minimumLevel != level)
                {
                    _minimumLevel = level;
                    changed = true;
                }
            }

            if (changed)
            {
                MinimumLevelChanged?.Invoke(level);
                Changed?.Invoke();
            }

            return new MinimumLevelScope(this, previous);
        }

        public IDisposable PushCategoryLevel(string categoryPrefix, LogLevel level)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool hadPrevious;
            LogLevel previous;
            var changed = false;
            lock (_gate)
            {
                hadPrevious = _categoryMinimumLevels.TryGetValue(categoryPrefix, out previous);
                if (!hadPrevious || previous != level)
                {
                    _categoryMinimumLevels[categoryPrefix] = level;
                    changed = true;
                }
            }

            if (changed)
            {
                Changed?.Invoke();
            }

            return new CategoryLevelScope(this, categoryPrefix, hadPrevious, previous);
        }

        public LogLevel GetEffectiveMinimumLevel(string? category)
        {
            lock (_gate)
            {
                var result = _minimumLevel;
                if (category is null || category.Length == 0 || _categoryMinimumLevels.Count == 0)
                {
                    return result;
                }

                var bestLength = -1;
                foreach (var pair in _categoryMinimumLevels)
                {
                    if (pair.Key.Length > bestLength && category.StartsWith(pair.Key, StringComparison.Ordinal))
                    {
                        bestLength = pair.Key.Length;
                        result = pair.Value;
                    }
                }

                return result;
            }
        }

        public bool IsEnabled(string? category, LogLevel level)
        {
            if (level == LogLevel.None)
            {
                return false;
            }

            var effective = GetEffectiveMinimumLevel(category);
            return effective != LogLevel.None && level >= effective;
        }

        private static void ValidateCategoryPrefix(string categoryPrefix)
        {
            if (categoryPrefix is null)
            {
                throw new ArgumentNullException(nameof(categoryPrefix));
            }

            if (string.IsNullOrWhiteSpace(categoryPrefix))
            {
                throw new ArgumentException(
                    "Category prefix must not be empty or white space.",
                    nameof(categoryPrefix)
                );
            }
        }

        private sealed class MinimumLevelScope : IDisposable
        {
            private LogLevelFilter? _filter;
            private readonly LogLevel _previous;

            public MinimumLevelScope(LogLevelFilter filter, LogLevel previous)
            {
                _filter = filter;
                _previous = previous;
            }

            public void Dispose()
            {
                var filter = Interlocked.Exchange(ref _filter, null);
                filter?.SetMinimumLevel(_previous);
            }
        }

        private sealed class CategoryLevelScope : IDisposable
        {
            private LogLevelFilter? _filter;
            private readonly string _categoryPrefix;
            private readonly bool _hadPrevious;
            private readonly LogLevel _previous;

            public CategoryLevelScope(LogLevelFilter filter, string categoryPrefix, bool hadPrevious, LogLevel previous)
            {
                _filter = filter;
                _categoryPrefix = categoryPrefix;
                _hadPrevious = hadPrevious;
                _previous = previous;
            }

            public void Dispose()
            {
                var filter = Interlocked.Exchange(ref _filter, null);
                if (filter is null)
                {
                    return;
                }

                if (_hadPrevious)
                {
                    filter.SetCategoryLevel(_categoryPrefix, _previous);
                }
                else
                {
                    filter.RemoveCategoryLevel(_categoryPrefix);
                }
            }
        }
    }
}
