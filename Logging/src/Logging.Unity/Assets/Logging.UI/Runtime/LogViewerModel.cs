#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using R3;
using UnityKits.Logging;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// ログビューアの状態。ログの蓄積（<see cref="LogBuffer"/>）と出力レベル制御（<see cref="LogLevelController"/>）を参照し、
    /// ビューア側の絞り込み条件（カテゴリ・キーワード）を持つ。表示対象が変わるたびに <see cref="Changed"/> が流れる。
    /// </summary>
    public sealed class LogViewerModel : IDisposable
    {
        private readonly LogBuffer _buffer;
        private readonly LogLevelController _levelController;
        private readonly Subject<Unit> _changed = new();
        private DisposableBag _disposables;

        public LogViewerModel(LogBuffer buffer, LogLevelController levelController)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            if (levelController is null)
                throw new ArgumentNullException(nameof(levelController));
            _buffer = buffer;
            _levelController = levelController;

            CategoryFilter = new ReactiveProperty<string>(string.Empty);
            Keyword = new ReactiveProperty<string>(string.Empty);

            _buffer.Added.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            _levelController.MinimumLevel.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            CategoryFilter.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
            Keyword.Subscribe(_ => NotifyChanged()).AddTo(ref _disposables);
        }

        /// <summary>表示・出力共通の最小レベル（レベル制御側と共有）</summary>
        public ReadOnlyReactiveProperty<LogLevel> MinimumLevel => _levelController.MinimumLevel;

        /// <summary>カテゴリの接頭辞フィルタ。空文字で絞らない</summary>
        public ReactiveProperty<string> CategoryFilter { get; }

        /// <summary>メッセージのキーワードフィルタ。空文字で絞らない</summary>
        public ReactiveProperty<string> Keyword { get; }

        public Observable<Unit> Changed => _changed;

        /// <summary>最小レベルを変更する（出力側のフィルタにも効く）</summary>
        public void SetMinimumLevel(LogLevel level) => _levelController.SetMinimumLevel(level);

        /// <summary>現在の条件で表示すべきログを古い順に返す</summary>
        public IReadOnlyList<LogEntry> GetVisibleEntries() => LogEntryFilter.Apply(_buffer.Snapshot(), _levelController.MinimumLevel.CurrentValue, NullIfEmpty(CategoryFilter.CurrentValue), NullIfEmpty(Keyword.CurrentValue));

        /// <summary>蓄積中のログに現れるカテゴリの一覧（重複なし・出現順）</summary>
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
