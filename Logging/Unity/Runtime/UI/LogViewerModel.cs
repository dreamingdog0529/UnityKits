using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging.UI
{
    /// <summary>
    /// ログビューアの表示状態・フィルタ条件・可視エントリ取得を管理するモデルです。
    /// </summary>
    public sealed class LogViewerModel : IDisposable
    {
        private readonly LogBuffer _buffer;
        private readonly LogLevelFilter _levelFilter;
        private readonly object _filterGate = new();
        private readonly object _snapshotGate = new();
        private readonly List<LogEntry> _snapshotScratch = new();
        private string _categoryFilter = string.Empty;
        private string _keyword = string.Empty;
        private int _disposed;

        /// <summary>
        /// 指定したログバッファとレベルフィルタを用いて <see cref="LogViewerModel"/> を初期化します。
        /// </summary>
        /// <param name="buffer">ログエントリを保持する <see cref="LogBuffer"/>。</param>
        /// <param name="levelFilter">最小ログレベルおよびカテゴリ別レベルを管理する <see cref="LogLevelFilter"/>。</param>
        /// <exception cref="ArgumentNullException"><paramref name="buffer"/> または <paramref name="levelFilter"/> が <see langword="null"/> の場合。</exception>
        public LogViewerModel(LogBuffer buffer, LogLevelFilter levelFilter)
        {
            _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
            _levelFilter = levelFilter ?? throw new ArgumentNullException(nameof(levelFilter));

            _buffer.Added += OnBufferAdded;
            _buffer.Cleared += OnBufferCleared;
            _levelFilter.Changed += OnFilterChanged;
        }

        /// <summary>
        /// ログバッファの内容またはフィルタ条件が変化したときに発生します。
        /// </summary>
        public event Action? Changed;

        /// <summary>
        /// 共有 <see cref="LogLevelFilter"/> の最小ログレベルを取得または設定します。
        /// 破棄後の設定は無視されます。
        /// </summary>
        public LogLevel MinimumLevel
        {
            get => _levelFilter.MinimumLevel;
            set
            {
                if (IsDisposed)
                {
                    return;
                }

                _levelFilter.MinimumLevel = value;
            }
        }

        /// <summary>
        /// 表示対象を絞り込むカテゴリプレフィックスを取得または設定します。
        /// <see langword="null"/> を指定した場合は空文字列へ正規化され、破棄後の設定は無視されます。
        /// </summary>
        public string CategoryFilter
        {
            get => Volatile.Read(ref _categoryFilter);
            set
            {
                if (IsDisposed)
                {
                    return;
                }

                var normalized = value ?? string.Empty;
                lock (_filterGate)
                {
                    if (IsDisposed || string.Equals(_categoryFilter, normalized, StringComparison.Ordinal))
                    {
                        return;
                    }

                    Volatile.Write(ref _categoryFilter, normalized);
                }

                NotifyChanged();
            }
        }

        /// <summary>
        /// メッセージ本文の絞り込みキーワード（大文字・小文字を区別しない部分一致）を取得または設定します。
        /// <see langword="null"/> を指定した場合は空文字列へ正規化され、破棄後の設定は無視されます。
        /// </summary>
        public string Keyword
        {
            get => Volatile.Read(ref _keyword);
            set
            {
                if (IsDisposed)
                {
                    return;
                }

                var normalized = value ?? string.Empty;
                lock (_filterGate)
                {
                    if (IsDisposed || string.Equals(_keyword, normalized, StringComparison.Ordinal))
                    {
                        return;
                    }

                    Volatile.Write(ref _keyword, normalized);
                }

                NotifyChanged();
            }
        }

        private bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        /// <summary>
        /// 現在のフィルタ条件に一致するログエントリの一覧を取得します。
        /// </summary>
        /// <returns>表示対象となる <see cref="LogEntry"/> の読み取り専用リスト。</returns>
        public IReadOnlyList<LogEntry> GetVisibleEntries()
        {
            var categoryFilter = Volatile.Read(ref _categoryFilter);
            var keyword = Volatile.Read(ref _keyword);

            lock (_snapshotGate)
            {
                _buffer.CopySnapshotTo(_snapshotScratch);
                var result = new List<LogEntry>(_snapshotScratch.Count);
                try
                {
                    for (var i = 0; i < _snapshotScratch.Count; i++)
                    {
                        var entry = _snapshotScratch[i];
                        if (Matches(entry, categoryFilter, keyword))
                        {
                            result.Add(entry);
                        }
                    }
                }
                finally
                {
                    _snapshotScratch.Clear();
                }

                return result;
            }
        }

        /// <summary>
        /// バッファ内に存在する空でないカテゴリ名の一覧を出現順かつ重複なしで取得します。
        /// </summary>
        /// <returns>重複を除いたカテゴリ名の読み取り専用リスト。</returns>
        public IReadOnlyList<string> GetCategories()
        {
            lock (_snapshotGate)
            {
                _buffer.CopySnapshotTo(_snapshotScratch);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var categories = new List<string>();
                try
                {
                    for (var i = 0; i < _snapshotScratch.Count; i++)
                    {
                        var category = _snapshotScratch[i].Category;
                        if (!string.IsNullOrEmpty(category) && seen.Add(category))
                        {
                            categories.Add(category);
                        }
                    }
                }
                finally
                {
                    _snapshotScratch.Clear();
                }

                return categories;
            }
        }

        /// <summary>
        /// 共有ログバッファ内のすべてのログエントリを消去します。破棄後の呼び出しは無視されます。
        /// </summary>
        // Clear の通知は LogBuffer.Cleared 購読経由で届くためここでは重ねて発火しない
        public void Clear()
        {
            if (IsDisposed)
            {
                return;
            }

            _buffer.Clear();
        }

        /// <summary>
        /// バッファおよびフィルタへのイベント購読を解除し、モデルを破棄します。
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _buffer.Added -= OnBufferAdded;
            _buffer.Cleared -= OnBufferCleared;
            _levelFilter.Changed -= OnFilterChanged;
        }

        private bool Matches(in LogEntry entry, string categoryFilter, string keyword)
        {
            if (!_levelFilter.IsEnabled(entry.Category, entry.Level))
            {
                return false;
            }

            if (categoryFilter.Length > 0 && !LogLevelFilter.IsCategoryMatch(entry.Category, categoryFilter))
            {
                return false;
            }

            if (keyword.Length > 0 && entry.Message.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) < 0)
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
            if (!IsDisposed)
            {
                Changed?.Invoke();
            }
        }
    }
}
