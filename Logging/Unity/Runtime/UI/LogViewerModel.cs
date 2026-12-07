using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerModel : IDisposable
    {
        private readonly LogBuffer _buffer;
        private readonly LogLevelFilter _levelFilter;
        private string _categoryFilter = string.Empty;
        private string _keyword = string.Empty;
        private bool _disposed;

        public LogViewerModel(LogBuffer buffer, LogLevelFilter levelFilter)
        {
            _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
            _levelFilter = levelFilter ?? throw new ArgumentNullException(nameof(levelFilter));

            _buffer.Added += OnBufferAdded;
            _buffer.Cleared += OnBufferCleared;
            _levelFilter.Changed += OnFilterChanged;
        }

        public event Action? Changed;

        public LogLevel MinimumLevel
        {
            get => _levelFilter.MinimumLevel;
            set => _levelFilter.MinimumLevel = value;
        }

        public string CategoryFilter
        {
            get => _categoryFilter;
            set => SetCategoryFilter(value);
        }

        public string Keyword
        {
            get => _keyword;
            set => SetKeyword(value);
        }

        public LogViewerModel SetMinimumLevel(LogLevel level)
        {
            _levelFilter.SetMinimumLevel(level);
            return this;
        }

        public LogViewerModel SetCategoryFilter(string? categoryPrefix)
        {
            var normalized = categoryPrefix ?? string.Empty;
            if (string.Equals(_categoryFilter, normalized, StringComparison.Ordinal))
            {
                return this;
            }

            _categoryFilter = normalized;
            NotifyChanged();
            return this;
        }

        public LogViewerModel SetKeyword(string? keyword)
        {
            var normalized = keyword ?? string.Empty;
            if (string.Equals(_keyword, normalized, StringComparison.Ordinal))
            {
                return this;
            }

            _keyword = normalized;
            NotifyChanged();
            return this;
        }

        public IReadOnlyList<LogEntry> GetVisibleEntries()
        {
            var snapshot = _buffer.GetSnapshot();
            var result = new List<LogEntry>(snapshot.Count);
            for (var i = 0; i < snapshot.Count; i++)
            {
                var entry = snapshot[i];
                if (Matches(entry))
                {
                    result.Add(entry);
                }
            }

            return result;
        }

        public IReadOnlyList<string> GetCategories()
        {
            var snapshot = _buffer.GetSnapshot();
            var categories = new List<string>();
            for (var i = 0; i < snapshot.Count; i++)
            {
                var category = snapshot[i].Category;
                if (!categories.Contains(category))
                {
                    categories.Add(category);
                }
            }

            return categories;
        }

        // Clear の通知は LogBuffer.Cleared 購読経由で届くためここでは重ねて発火しない
        public void Clear() => _buffer.Clear();

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _buffer.Added -= OnBufferAdded;
            _buffer.Cleared -= OnBufferCleared;
            _levelFilter.Changed -= OnFilterChanged;
        }

        private bool Matches(in LogEntry entry)
        {
            if (!_levelFilter.IsEnabled(entry.Category, entry.Level))
            {
                return false;
            }

            if (_categoryFilter.Length > 0 && !entry.Category.StartsWith(_categoryFilter, StringComparison.Ordinal))
            {
                return false;
            }

            if (_keyword.Length > 0 && entry.Message.IndexOf(_keyword, StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            return true;
        }

        private void OnBufferAdded(LogEntry _) => NotifyChanged();

        private void OnBufferCleared() => NotifyChanged();

        private void OnFilterChanged() => NotifyChanged();

        private void NotifyChanged()
        {
            if (!_disposed)
            {
                Changed?.Invoke();
            }
        }
    }
}
