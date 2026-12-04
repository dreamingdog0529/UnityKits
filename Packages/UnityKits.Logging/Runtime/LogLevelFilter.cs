using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging
{
    public sealed class LogLevelFilter : IDisposable
    {
        private readonly Dictionary<string, LogLevel> _categoryMinimumLevels = new(StringComparer.Ordinal);
        private readonly Subject<Unit> _changed = new();
        private readonly object _gate = new();
        private LogLevel _minimumLevel;
        private bool _disposed;

        public LogLevelFilter(LogLevel minimumLevel = LogLevel.Trace)
        {
            _minimumLevel = minimumLevel;
        }

        public LogLevel MinimumLevel
        {
            get
            {
                lock (_gate)
                    return _minimumLevel;
            }
            set
            {
                bool notify;
                lock (_gate)
                {
                    if (_minimumLevel == value)
                        return;

                    _minimumLevel = value;
                    notify = !_disposed;
                }

                // 購読者の再入でデッドロックしないようロックの外で通知する
                if (notify)
                    _changed.OnNext(Unit.Default);
            }
        }

        public Observable<Unit> Changed => _changed;

        public void SetCategoryLevel(string categoryPrefix, LogLevel level)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool notify;
            lock (_gate)
            {
                if (_categoryMinimumLevels.TryGetValue(categoryPrefix, out var existing) && existing == level)
                    return;

                _categoryMinimumLevels[categoryPrefix] = level;
                notify = !_disposed;
            }

            if (notify)
                _changed.OnNext(Unit.Default);
        }

        public bool RemoveCategoryLevel(string categoryPrefix)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool removed;
            bool notify;
            lock (_gate)
            {
                removed = _categoryMinimumLevels.Remove(categoryPrefix);
                notify = removed && !_disposed;
            }

            if (notify)
                _changed.OnNext(Unit.Default);

            return removed;
        }

        public void ClearCategoryLevels()
        {
            bool notify;
            lock (_gate)
            {
                if (_categoryMinimumLevels.Count == 0)
                    return;

                _categoryMinimumLevels.Clear();
                notify = !_disposed;
            }

            if (notify)
                _changed.OnNext(Unit.Default);
        }

        public LogLevel GetEffectiveMinimumLevel(string? category)
        {
            lock (_gate)
            {
                var result = _minimumLevel;
                if (category is null || category.Length == 0 || _categoryMinimumLevels.Count == 0)
                    return result;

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
                return false;

            var effective = GetEffectiveMinimumLevel(category);
            return effective != LogLevel.None && level >= effective;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
            }

            _changed.OnCompleted();
            _changed.Dispose();
        }

        private static void ValidateCategoryPrefix(string categoryPrefix)
        {
            if (categoryPrefix is null)
                throw new ArgumentNullException(nameof(categoryPrefix));
            if (string.IsNullOrWhiteSpace(categoryPrefix))
                throw new ArgumentException("Category prefix must not be empty or white space.", nameof(categoryPrefix));
        }
    }
}
