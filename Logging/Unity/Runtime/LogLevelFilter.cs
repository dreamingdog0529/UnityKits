using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>
    /// グローバル最小ログレベルおよびカテゴリ接頭辞ごとの上書きレベルを実行時に管理するフィルタです。
    /// </summary>
    /// <remarks>
    /// 状態変更イベントはデッドロックや再入を防ぐため内部ロックの外で通知されます。
    /// 並行更新時のイベント通知順序は保証されないため、最新の状態が必要な購読者はプロパティを再参照してください。
    /// また、<see cref="PushMinimumLevel"/> および <see cref="PushCategoryLevel"/> が返すスコープは
    /// LIFO（後入れ先出し）順で破棄することを前提としています。
    /// </remarks>
    public sealed class LogLevelFilter
    {
        private readonly Dictionary<string, LogLevel> _categoryMinimumLevels = new(StringComparer.Ordinal);
        private readonly object _gate = new();
        private Action? _changedDelegate;
        private volatile Action[] _changedHandlers = Array.Empty<Action>();
        private Action<LogLevel>? _minimumLevelChangedDelegate;
        private volatile Action<LogLevel>[] _minimumLevelChangedHandlers = Array.Empty<Action<LogLevel>>();
        private LogLevel _minimumLevel;
        private long _version;
        private volatile FilterSnapshot _snapshot;

        /// <summary>
        /// 指定したグローバル最小ログレベルで <see cref="LogLevelFilter"/> の新しいインスタンスを初期化します。
        /// </summary>
        /// <param name="minimumLevel">既定の最小ログレベル。</param>
        public LogLevelFilter(LogLevel minimumLevel = LogLevel.Trace)
        {
            _minimumLevel = minimumLevel;
            _snapshot = new FilterSnapshot(minimumLevel, Array.Empty<KeyValuePair<string, LogLevel>>());
        }

        /// <summary>
        /// グローバル最小レベルまたはカテゴリ別上書き設定が変更されたときに発生します（ロック外通知）。
        /// </summary>
        /// <remarks>
        /// 購読者内で例外が発生した場合でも残りの購読者すべてを呼び出したうえで、1 件なら元の例外、複数件なら <see cref="AggregateException"/> を変更呼び出し元へ再送出します。
        /// 並行更新時のイベント通知順序は保証されません。
        /// </remarks>
        public event Action? Changed
        {
            add
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _changedDelegate = (Action?)Delegate.Combine(_changedDelegate, value);
                    _changedHandlers = BuildHandlerArray(_changedDelegate);
                }
            }
            remove
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _changedDelegate = (Action?)Delegate.Remove(_changedDelegate, value);
                    _changedHandlers = BuildHandlerArray(_changedDelegate);
                }
            }
        }

        /// <summary>
        /// グローバル最小レベル（<see cref="MinimumLevel"/>）が変更されたときに発生します（ロック外通知）。
        /// </summary>
        /// <remarks>
        /// 購読者内で例外が発生した場合でも残りの購読者すべてを呼び出したうえで、1 件なら元の例外、複数件なら <see cref="AggregateException"/> を変更呼び出し元へ再送出します。
        /// 並行更新時のイベント通知順序は保証されないため、最新の値は <see cref="MinimumLevel"/> を参照してください。
        /// </remarks>
        public event Action<LogLevel>? MinimumLevelChanged
        {
            add
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _minimumLevelChangedDelegate = (Action<LogLevel>?)
                        Delegate.Combine(_minimumLevelChangedDelegate, value);
                    _minimumLevelChangedHandlers = BuildHandlerArray(_minimumLevelChangedDelegate);
                }
            }
            remove
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _minimumLevelChangedDelegate = (Action<LogLevel>?)
                        Delegate.Remove(_minimumLevelChangedDelegate, value);
                    _minimumLevelChangedHandlers = BuildHandlerArray(_minimumLevelChangedDelegate);
                }
            }
        }

        /// <summary>
        /// グローバルな最小ログレベルを取得または設定します。
        /// </summary>
        /// <remarks>
        /// 値が変化した場合、内部ロック解放後に <see cref="MinimumLevelChanged"/> および <see cref="Changed"/> が通知されます。
        /// イベント購読者が例外を送出した場合、全購読者の実行後に例外（複数件の場合は <see cref="AggregateException"/>）が再送出されます。
        /// 並行更新時のイベント通知順序は保証されません。
        /// </remarks>
        public LogLevel MinimumLevel
        {
            get => _snapshot.MinimumLevel;
            set
            {
                lock (_gate)
                {
                    if (_minimumLevel == value)
                    {
                        return;
                    }

                    _minimumLevel = value;
                    _version++;
                    _snapshot = new FilterSnapshot(value, _snapshot.SortedCategories);
                }

                // 購読者の再入でデッドロックしないようロックの外で通知する
                NotifyMinimumLevelAndChanged(value);
            }
        }

        /// <summary>
        /// 指定したカテゴリ接頭辞に対する最小ログレベルを設定または更新します。
        /// </summary>
        /// <param name="categoryPrefix">ドット区切りのカテゴリ接頭辞。</param>
        /// <param name="level">設定する最小ログレベル。</param>
        /// <exception cref="ArgumentNullException"><paramref name="categoryPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="categoryPrefix"/> が空文字列または空白文字のみの場合。</exception>
        /// <remarks>
        /// 状態が変化した場合、内部ロック解放後に <see cref="Changed"/> が通知されます。
        /// イベント購読者が例外を送出した場合、全購読者の実行後に例外（複数件の場合は <see cref="AggregateException"/>）が再送出されます。
        /// 並行更新時のイベント通知順序は保証されません。
        /// </remarks>
        public void SetCategoryLevel(string categoryPrefix, LogLevel level)
        {
            ValidateCategoryPrefix(categoryPrefix);

            lock (_gate)
            {
                if (_categoryMinimumLevels.TryGetValue(categoryPrefix, out var existing) && existing == level)
                {
                    return;
                }

                _categoryMinimumLevels[categoryPrefix] = level;
                _version++;
                UpdateSnapshotLocked();
            }

            NotifyChanged();
        }

        /// <summary>
        /// 指定したカテゴリ接頭辞に対する最小ログレベルの上書きを削除します。
        /// </summary>
        /// <param name="categoryPrefix">削除するカテゴリ接頭辞。</param>
        /// <returns>該当する上書き設定が存在し削除された場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="categoryPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="categoryPrefix"/> が空文字列または空白文字のみの場合。</exception>
        /// <remarks>
        /// 上書きが削除された場合、内部ロック解放後に <see cref="Changed"/> が通知されます。
        /// イベント購読者が例外を送出した場合、全購読者の実行後に例外（複数件の場合は <see cref="AggregateException"/>）が再送出されます。
        /// 並行更新時のイベント通知順序は保証されません。
        /// </remarks>
        public bool RemoveCategoryLevel(string categoryPrefix)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool removed;
            lock (_gate)
            {
                removed = _categoryMinimumLevels.Remove(categoryPrefix);
                if (removed)
                {
                    _version++;
                    UpdateSnapshotLocked();
                }
            }

            if (removed)
            {
                NotifyChanged();
            }

            return removed;
        }

        /// <summary>
        /// 登録されているすべてのカテゴリ別最小ログレベル上書きを削除します。
        /// </summary>
        /// <remarks>
        /// 1 件以上の上書きが削除された場合、内部ロック解放後に <see cref="Changed"/> が通知されます。
        /// イベント購読者が例外を送出した場合、全購読者の実行後に例外（複数件の場合は <see cref="AggregateException"/>）が再送出されます。
        /// 並行更新時のイベント通知順序は保証されません。
        /// </remarks>
        public void ClearCategoryLevels()
        {
            lock (_gate)
            {
                if (_categoryMinimumLevels.Count == 0)
                {
                    return;
                }

                _categoryMinimumLevels.Clear();
                _version++;
                _snapshot = new FilterSnapshot(_minimumLevel, Array.Empty<KeyValuePair<string, LogLevel>>());
            }

            NotifyChanged();
        }

        /// <summary>
        /// 現在のカテゴリ別最小ログレベル上書きのコピーを返します。
        /// </summary>
        /// <returns>カテゴリ接頭辞と最小ログレベルの読み取り専用ディクショナリ。</returns>
        public IReadOnlyDictionary<string, LogLevel> GetCategoryLevels()
        {
            lock (_gate)
            {
                return new Dictionary<string, LogLevel>(_categoryMinimumLevels, StringComparer.Ordinal);
            }
        }

        /// <summary>
        /// グローバル最小ログレベルを一時的に変更し、破棄時に元の値へ復元するスコープを返します。
        /// </summary>
        /// <param name="level">スコープ内で有効にする最小ログレベル。</param>
        /// <returns>破棄時に以前の最小ログレベルへ戻す <see cref="IDisposable"/> スコープ。</returns>
        /// <remarks>
        /// スコープは LIFO（後入れ先出し）順で破棄する必要があります。
        /// イベント購読者が例外を送出した場合、他の更新が割り込んでいなければ状態変更をロールバックして復元通知を行った上で元の例外を再送出します。
        /// </remarks>
        public IDisposable PushMinimumLevel(LogLevel level)
        {
            LogLevel previous;
            var changed = false;
            var assignedVersion = 0L;
            lock (_gate)
            {
                previous = _minimumLevel;
                if (_minimumLevel != level)
                {
                    _minimumLevel = level;
                    assignedVersion = ++_version;
                    _snapshot = new FilterSnapshot(level, _snapshot.SortedCategories);
                    changed = true;
                }
            }

            if (changed)
            {
                try
                {
                    NotifyMinimumLevelAndChanged(level);
                }
                catch
                {
                    var rolledBack = false;
                    lock (_gate)
                    {
                        if (_version == assignedVersion)
                        {
                            _minimumLevel = previous;
                            _version++;
                            _snapshot = new FilterSnapshot(previous, _snapshot.SortedCategories);
                            rolledBack = true;
                        }
                    }

                    if (rolledBack)
                    {
                        try
                        {
                            NotifyMinimumLevelAndChanged(previous);
                        }
                        catch (Exception)
                        {
                            // 復元通知の例外で元の例外を隠蔽しない
                        }
                    }

                    throw;
                }
            }

            return new MinimumLevelScope(this, previous);
        }

        /// <summary>
        /// 指定したカテゴリ接頭辞の最小ログレベルを一時的に変更し、破棄時に元の状態へ復元するスコープを返します。
        /// </summary>
        /// <param name="categoryPrefix">一時的に上書きするカテゴリ接頭辞。</param>
        /// <param name="level">スコープ内で有効にする最小ログレベル。</param>
        /// <returns>破棄時に以前の上書き状態へ戻す <see cref="IDisposable"/> スコープ。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="categoryPrefix"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ArgumentException"><paramref name="categoryPrefix"/> が空文字列または空白文字のみの場合。</exception>
        /// <remarks>
        /// スコープは LIFO（後入れ先出し）順で破棄する必要があります。
        /// イベント購読者が例外を送出した場合、他の更新が割り込んでいなければ状態変更をロールバックして復元通知を行った上で元の例外を再送出します。
        /// </remarks>
        public IDisposable PushCategoryLevel(string categoryPrefix, LogLevel level)
        {
            ValidateCategoryPrefix(categoryPrefix);

            bool hadPrevious;
            LogLevel previous;
            var changed = false;
            var assignedVersion = 0L;
            lock (_gate)
            {
                hadPrevious = _categoryMinimumLevels.TryGetValue(categoryPrefix, out previous);
                if (!hadPrevious || previous != level)
                {
                    _categoryMinimumLevels[categoryPrefix] = level;
                    assignedVersion = ++_version;
                    UpdateSnapshotLocked();
                    changed = true;
                }
            }

            if (changed)
            {
                try
                {
                    NotifyChanged();
                }
                catch
                {
                    var rolledBack = false;
                    lock (_gate)
                    {
                        if (_version == assignedVersion)
                        {
                            if (hadPrevious)
                            {
                                _categoryMinimumLevels[categoryPrefix] = previous;
                            }
                            else
                            {
                                _categoryMinimumLevels.Remove(categoryPrefix);
                            }

                            _version++;
                            UpdateSnapshotLocked();
                            rolledBack = true;
                        }
                    }

                    if (rolledBack)
                    {
                        try
                        {
                            NotifyChanged();
                        }
                        catch (Exception)
                        {
                            // 復元通知の例外で元の例外を隠蔽しない
                        }
                    }

                    throw;
                }
            }

            return new CategoryLevelScope(this, categoryPrefix, hadPrevious, previous);
        }

        /// <summary>
        /// 指定したカテゴリに対して適用される実効最小ログレベルをロックフリーで取得します。
        /// </summary>
        /// <param name="category">判定対象のカテゴリ名。</param>
        /// <returns>最長一致するカテゴリ上書きのログレベル。一致しない場合は <see cref="MinimumLevel"/>。</returns>
        public LogLevel GetEffectiveMinimumLevel(string? category)
        {
            var snapshot = _snapshot;
            var result = snapshot.MinimumLevel;
            if (category is null || category.Length == 0 || snapshot.SortedCategories.Length == 0)
            {
                return result;
            }

            var categories = snapshot.SortedCategories;
            for (var i = 0; i < categories.Length; i++)
            {
                if (IsCategoryMatch(category, categories[i].Key))
                {
                    return categories[i].Value;
                }
            }

            return result;
        }

        /// <summary>
        /// 指定したカテゴリおよびログレベルが出力対象として有効かどうかをロックフリーで判定します。
        /// </summary>
        /// <param name="category">判定対象のカテゴリ名。</param>
        /// <param name="level">判定対象のログレベル。</param>
        /// <returns>有効な場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
        public bool IsEnabled(string? category, LogLevel level)
        {
            if (level < LogLevel.Trace || level >= LogLevel.None)
            {
                return false;
            }

            var effective = GetEffectiveMinimumLevel(category);
            return effective >= LogLevel.Trace && effective < LogLevel.None && level >= effective;
        }

        internal static bool IsCategoryMatch(string category, string prefix)
        {
            if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(prefix))
            {
                return false;
            }

            if (!category.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            if (prefix[prefix.Length - 1] == '.')
            {
                return true;
            }

            return category.Length == prefix.Length || category[prefix.Length] == '.';
        }

        private void UpdateSnapshotLocked()
        {
            if (_categoryMinimumLevels.Count == 0)
            {
                _snapshot = new FilterSnapshot(_minimumLevel, Array.Empty<KeyValuePair<string, LogLevel>>());
                return;
            }

            var sorted = new KeyValuePair<string, LogLevel>[_categoryMinimumLevels.Count];
            var index = 0;
            foreach (var pair in _categoryMinimumLevels)
            {
                sorted[index++] = pair;
            }

            Array.Sort(sorted, CompareCategoryEntries);
            _snapshot = new FilterSnapshot(_minimumLevel, sorted);
        }

        private static int CompareCategoryEntries(KeyValuePair<string, LogLevel> a, KeyValuePair<string, LogLevel> b)
        {
            var lengthCompare = b.Key.Length.CompareTo(a.Key.Length);
            return lengthCompare != 0 ? lengthCompare : StringComparer.Ordinal.Compare(a.Key, b.Key);
        }

        private static TDelegate[] BuildHandlerArray<TDelegate>(TDelegate? combined)
            where TDelegate : Delegate
        {
            if (combined is null)
            {
                return Array.Empty<TDelegate>();
            }

            var list = combined.GetInvocationList();
            var array = new TDelegate[list.Length];
            for (var i = 0; i < list.Length; i++)
            {
                array[i] = (TDelegate)list[i];
            }

            return array;
        }

        private void NotifyMinimumLevelAndChanged(LogLevel level)
        {
            List<Exception>? exceptions = null;

            var minHandlers = _minimumLevelChangedHandlers;
            for (var i = 0; i < minHandlers.Length; i++)
            {
                try
                {
                    minHandlers[i](level);
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }

            InvokeActionHandlers(_changedHandlers, ref exceptions);
            ThrowIfAny(exceptions);
        }

        private void NotifyChanged()
        {
            List<Exception>? exceptions = null;
            InvokeActionHandlers(_changedHandlers, ref exceptions);
            ThrowIfAny(exceptions);
        }

        private static void InvokeActionHandlers(Action[] handlers, ref List<Exception>? exceptions)
        {
            for (var i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i]();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }
        }

        private static void ThrowIfAny(List<Exception>? exceptions)
        {
            if (exceptions is null || exceptions.Count == 0)
            {
                return;
            }

            if (exceptions.Count == 1)
            {
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            }

            throw new AggregateException(exceptions);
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

        private sealed class FilterSnapshot
        {
            public readonly LogLevel MinimumLevel;
            public readonly KeyValuePair<string, LogLevel>[] SortedCategories;

            public FilterSnapshot(LogLevel minimumLevel, KeyValuePair<string, LogLevel>[] sortedCategories)
            {
                MinimumLevel = minimumLevel;
                SortedCategories = sortedCategories;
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
                if (filter is not null)
                {
                    filter.MinimumLevel = _previous;
                }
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
