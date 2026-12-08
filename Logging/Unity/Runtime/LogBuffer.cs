using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    /// <summary>
    /// 直近のログエントリを固定長のリングバッファで保持するスレッドセーフなバッファです。
    /// </summary>
    public sealed class LogBuffer
    {
        /// <summary>
        /// 既定のバッファ最大保持件数（512 件）です。
        /// </summary>
        public const int DefaultCapacity = 512;

        private const int EstimatedCharsPerEntry = 96;

        private readonly LogEntry[] _entries;
        private readonly object _gate = new();
        private Action<LogEntry>? _addedDelegate;
        private volatile Action<LogEntry>[] _addedHandlers = Array.Empty<Action<LogEntry>>();
        private Action? _clearedDelegate;
        private volatile Action[] _clearedHandlers = Array.Empty<Action>();
        private int _head;
        private int _count;
        private LogEntry _latest;
        private bool _hasLatest;

        /// <summary>
        /// 指定した最大保持件数で <see cref="LogBuffer"/> の新しいインスタンスを初期化します。
        /// </summary>
        /// <param name="capacity">バッファに保持する最大エントリ数（1 以上）。</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> が 0 以下の場合。</exception>
        public LogBuffer(int capacity = DefaultCapacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    capacity,
                    "Capacity must be greater than zero."
                );
            }

            Capacity = capacity;
            _entries = new LogEntry[capacity];
        }

        /// <summary>
        /// 新しいログエントリが追加されたときに発生します（ロック外通知）。
        /// </summary>
        /// <remarks>
        /// 各購読者は個別に呼び出され、購読者内で発生した例外は他の購読者およびログ出力元へ波及しないよう隔離されます。
        /// </remarks>
        public event Action<LogEntry>? Added
        {
            add
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _addedDelegate = (Action<LogEntry>?)Delegate.Combine(_addedDelegate, value);
                    _addedHandlers = BuildHandlerArray(_addedDelegate);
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
                    _addedDelegate = (Action<LogEntry>?)Delegate.Remove(_addedDelegate, value);
                    _addedHandlers = BuildHandlerArray(_addedDelegate);
                }
            }
        }

        /// <summary>
        /// バッファがクリアされたときに発生します（ロック外通知）。
        /// </summary>
        /// <remarks>
        /// 各購読者は個別に呼び出され、購読者内で発生した例外は他の購読者へ波及しないよう隔離されます。
        /// </remarks>
        public event Action? Cleared
        {
            add
            {
                if (value is null)
                {
                    return;
                }

                lock (_gate)
                {
                    _clearedDelegate = (Action?)Delegate.Combine(_clearedDelegate, value);
                    _clearedHandlers = BuildHandlerArray(_clearedDelegate);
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
                    _clearedDelegate = (Action?)Delegate.Remove(_clearedDelegate, value);
                    _clearedHandlers = BuildHandlerArray(_clearedDelegate);
                }
            }
        }

        /// <summary>
        /// バッファが保持できる最大エントリ数を取得します。
        /// </summary>
        public int Capacity { get; }

        /// <summary>
        /// 現在バッファに保持されているエントリ数を取得します。
        /// </summary>
        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _count;
                }
            }
        }

        /// <summary>
        /// ログエントリをバッファへ追加します。容量に達している場合は最も古いエントリを上書きします。
        /// </summary>
        /// <param name="entry">追加するログエントリ。</param>
        public void Add(LogEntry entry)
        {
            lock (_gate)
            {
                if (_count < _entries.Length)
                {
                    var tail = (_head + _count) % _entries.Length;
                    _entries[tail] = entry;
                    _count++;
                }
                else
                {
                    _entries[_head] = entry;
                    _head = (_head + 1) % _entries.Length;
                }

                _latest = entry;
                _hasLatest = true;
            }

            // 購読者の再入でデッドロックしないようロックの外で通知する
            NotifyAdded(_addedHandlers, entry);
        }

        /// <summary>
        /// 最後に追加された最新のログエントリの取得を試みます。
        /// </summary>
        /// <param name="entry">取得できた場合は最新のログエントリ、バッファが空の場合は既定値。</param>
        /// <returns>バッファに 1 件以上のエントリが存在する場合は <see langword="true"/>、空の場合は <see langword="false"/>。</returns>
        public bool TryGetLatest(out LogEntry entry)
        {
            lock (_gate)
            {
                if (_hasLatest)
                {
                    entry = _latest;
                    return true;
                }

                entry = default;
                return false;
            }
        }

        /// <summary>
        /// 指定したログレベルと一致するエントリ数を集計します。
        /// </summary>
        /// <param name="level">集計対象のログレベル。</param>
        /// <returns>一致したエントリ数。</returns>
        public int CountByLevel(LogLevel level)
        {
            lock (_gate)
            {
                var count = 0;
                for (var i = 0; i < _count; i++)
                {
                    if (_entries[GetPhysicalIndex(i)].Level == level)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        /// <summary>
        /// 現在保持されている全ログエントリのスナップショットを古い順で取得します。
        /// </summary>
        /// <returns>古い順に並んだログエントリの読み取り専用リスト。</returns>
        public IReadOnlyList<LogEntry> GetSnapshot()
        {
            lock (_gate)
            {
                if (_count == 0)
                {
                    return Array.Empty<LogEntry>();
                }

                var result = new LogEntry[_count];
                var firstPart = Math.Min(_count, _entries.Length - _head);
                Array.Copy(_entries, _head, result, 0, firstPart);
                if (firstPart < _count)
                {
                    Array.Copy(_entries, 0, result, firstPart, _count - firstPart);
                }

                return result;
            }
        }

        /// <summary>
        /// 指定した最小ログレベル以上のログエントリのスナップショットを古い順で取得します。
        /// </summary>
        /// <param name="minimumLevel">含める最小ログレベル。<see cref="LogLevel.None"/> または未定義のログレベルの場合は空配列を返します。</param>
        /// <returns>条件に一致するログエントリの読み取り専用リスト。</returns>
        public IReadOnlyList<LogEntry> GetSnapshot(LogLevel minimumLevel)
        {
            if (minimumLevel < LogLevel.Trace || minimumLevel >= LogLevel.None)
            {
                return Array.Empty<LogEntry>();
            }

            lock (_gate)
            {
                if (_count == 0)
                {
                    return Array.Empty<LogEntry>();
                }

                var list = new List<LogEntry>(_count);
                for (var i = 0; i < _count; i++)
                {
                    var entry = _entries[GetPhysicalIndex(i)];
                    if (entry.Level >= minimumLevel && entry.Level < LogLevel.None)
                    {
                        list.Add(entry);
                    }
                }

                return list;
            }
        }

        /// <summary>
        /// 指定した最小ログレベル以上のログエントリを整形済み文字列として出力します。
        /// </summary>
        /// <param name="minimumLevel">含める最小ログレベル。</param>
        /// <returns>整形されたログ文字列。</returns>
        public string FormatSnapshot(LogLevel minimumLevel = LogLevel.Trace)
        {
            var snapshot = GetSnapshot(minimumLevel);
            if (snapshot.Count == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder(snapshot.Count * EstimatedCharsPerEntry);
            using var writer = new StringWriter(builder, CultureInfo.InvariantCulture);
            WriteSnapshot(writer, snapshot);
            return builder.ToString();
        }

        /// <summary>
        /// 指定した最小ログレベル以上のログエントリを <see cref="TextWriter"/> へ書き込みます。
        /// </summary>
        /// <param name="writer">出力先の <see cref="TextWriter"/>。</param>
        /// <param name="minimumLevel">含める最小ログレベル。</param>
        /// <exception cref="ArgumentNullException"><paramref name="writer"/> が <see langword="null"/> の場合。</exception>
        public void WriteTo(TextWriter writer, LogLevel minimumLevel = LogLevel.Trace)
        {
            if (writer is null)
            {
                throw new ArgumentNullException(nameof(writer));
            }

            var snapshot = GetSnapshot(minimumLevel);
            WriteSnapshot(writer, snapshot);
        }

        /// <summary>
        /// バッファ内の全ログエントリを消去し、<see cref="Cleared"/> イベントを通知します。
        /// </summary>
        public void Clear()
        {
            lock (_gate)
            {
                Array.Clear(_entries, 0, _entries.Length);
                _head = 0;
                _count = 0;
                _latest = default;
                _hasLatest = false;
            }

            NotifyCleared(_clearedHandlers);
        }

        internal void CopySnapshotTo(List<LogEntry> destination)
        {
            if (destination is null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            lock (_gate)
            {
                destination.Clear();
                if (destination.Capacity < _count)
                {
                    destination.Capacity = _count;
                }

                for (var i = 0; i < _count; i++)
                {
                    destination.Add(_entries[GetPhysicalIndex(i)]);
                }
            }
        }

        private int GetPhysicalIndex(int logicalIndex)
        {
            var index = _head + logicalIndex;
            if (index >= _entries.Length)
            {
                index -= _entries.Length;
            }

            return index;
        }

        private static void WriteSnapshot(TextWriter writer, IReadOnlyList<LogEntry> snapshot)
        {
            for (var i = 0; i < snapshot.Count; i++)
            {
                var entry = snapshot[i];
                writer.Write('[');
                writer.Write(entry.Timestamp.ToString("O", CultureInfo.InvariantCulture));
                writer.Write("] [");
                writer.Write(FormatLogLevel(entry.Level));
                writer.Write("] ");
                writer.Write(entry.Category);
                writer.Write(": ");
                writer.WriteLine(entry.Message);
                if (entry.Exception is not null)
                {
                    writer.WriteLine(entry.Exception);
                }
            }
        }

        private static string FormatLogLevel(LogLevel level) =>
            level switch
            {
                LogLevel.Trace => "Trace",
                LogLevel.Debug => "Debug",
                LogLevel.Information => "Information",
                LogLevel.Warning => "Warning",
                LogLevel.Error => "Error",
                LogLevel.Critical => "Critical",
                LogLevel.None => "None",
                _ => level.ToString(),
            };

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

        private static void NotifyAdded(Action<LogEntry>[] handlers, LogEntry entry)
        {
            for (var i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i](entry);
                }
                catch (Exception)
                {
                    // 1 件の購読者例外で他の購読者やログ出力元を落とさない
                }
            }
        }

        private static void NotifyCleared(Action[] handlers)
        {
            for (var i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i]();
                }
                catch (Exception)
                {
                    // 1 件の購読者例外で他の購読者を落とさない
                }
            }
        }
    }
}
