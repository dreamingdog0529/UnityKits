using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;
using UnityKits.Logging;

namespace UnityKits.Logging.UI
{
    public sealed class LogViewerModel : IDisposable
    {
        private readonly LogBuffer _buffer;
        private readonly RuntimeLogLevelFilter _levelFilter;
        private readonly Subject<Unit> _changed = new();
        private DisposableBag _disposables;

        public LogViewerModel(LogBuffer buffer, RuntimeLogLevelFilter levelFilter)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            if (levelFilter is null)
                throw new ArgumentNullException(nameof(levelFilter));
            _buffer = buffer;
            _levelFilter = levelFilter;

            CategoryFilter = new ReactiveProperty<string>(string.Empty);
            Keyword = new ReactiveProperty<string>(string.Empty);

            _buffer.Added.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            _levelFilter.MinimumLevel.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            CategoryFilter.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            Keyword.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
        }

        public ReadOnlyReactiveProperty<LogLevel> MinimumLevel => _levelFilter.MinimumLevel;

        public ReactiveProperty<string> CategoryFilter { get; }

        public ReactiveProperty<string> Keyword { get; }

        public Observable<Unit> Changed => _changed;

        public void SetMinimumLevel(LogLevel level) => _levelFilter.SetMinimumLevel(level);

        public IReadOnlyList<LogEntry> GetVisibleEntries() => LogEntryDisplayFilter.Apply(_buffer.Snapshot(), _levelFilter.MinimumLevel.CurrentValue, NullIfEmpty(CategoryFilter.CurrentValue), NullIfEmpty(Keyword.CurrentValue));

        public IReadOnlyList<string> GetCategories()
        {
            var categories = new List<string>();
            foreach (var entry in _buffer.Snapshot())
            {
                if (!categories.Contains(entry.Category))
                    categories.Add(entry.Category);
            }

            return categories;
        }

        public void Clear()
        {
            _buffer.Clear();
            NotifyChanged();
        }

        public void Dispose()
        {
            _disposables.Dispose();
            CategoryFilter.Dispose();
            Keyword.Dispose();
            _changed.Dispose();
        }

        private void NotifyChanged() => _changed.OnNext(Unit.Default);

        private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;
    }
}
