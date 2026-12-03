using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerModel : IDisposable
    {
        private readonly LogBuffer _buffer;
        private readonly LogLevelFilter _levelFilter;
        private readonly Subject<Unit> _changed = new();
        private DisposableBag _disposables;
        private string _categoryFilter = string.Empty;
        private string _keyword = string.Empty;
        private bool _disposed;

        public LogViewerModel(LogBuffer buffer, LogLevelFilter levelFilter)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            if (levelFilter is null)
                throw new ArgumentNullException(nameof(levelFilter));

            _buffer = buffer;
            _levelFilter = levelFilter;

            _buffer.Added.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            _buffer.Cleared.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            _levelFilter.Changed.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
        }

        public LogLevel MinimumLevel
        {
            get => _levelFilter.MinimumLevel;
            set => _levelFilter.MinimumLevel = value;
        }

        public string CategoryFilter
        {
            get => _categoryFilter;
            set
            {
                var normalized = value ?? string.Empty;
                if (string.Equals(_categoryFilter, normalized, StringComparison.Ordinal))
                    return;

                _categoryFilter = normalized;
                NotifyChanged();
            }
        }

        public string Keyword
        {
            get => _keyword;
            set
            {
                var normalized = value ?? string.Empty;
                if (string.Equals(_keyword, normalized, StringComparison.Ordinal))
                    return;

                _keyword = normalized;
                NotifyChanged();
            }
        }

        public Observable<Unit> Changed => _changed;

        public IReadOnlyList<LogEntry> GetVisibleEntries()
        {
            var snapshot = _buffer.GetSnapshot();
            var result = new List<LogEntry>(snapshot.Count);
            for (var i = 0; i < snapshot.Count; i++)
            {
                var entry = snapshot[i];
                if (Matches(entry))
                    result.Add(entry);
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
                    categories.Add(category);
            }

            return categories;
        }

        // Clear の通知は LogBuffer.Cleared 購読経由で届くためここでは重ねて発火しない
        public void Clear() => _buffer.Clear();

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _disposables.Dispose();
            _changed.OnCompleted();
            _changed.Dispose();
        }

        private bool Matches(in LogEntry entry)
        {
            if (!_levelFilter.IsEnabled(entry.Category, entry.Level))
                return false;

            if (_categoryFilter.Length > 0 && !entry.Category.StartsWith(_categoryFilter, StringComparison.Ordinal))
                return false;

            if (_keyword.Length > 0 && entry.Message.IndexOf(_keyword, StringComparison.OrdinalIgnoreCase) < 0)
                return false;

            return true;
        }

        private void NotifyChanged()
        {
            if (!_disposed)
                _changed.OnNext(Unit.Default);
        }
    }
}
