#nullable enable
using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Logging
{
    /// <summary>
    /// ビューア表示用に直近のログを保持するリングバッファ。
    /// 容量を超えた分は古いものから捨てる。スレッドセーフ。
    /// </summary>
    public sealed class LogBuffer : IDisposable
    {
        public const int DefaultCapacity = 512;

        private readonly Queue<LogEntry> _entries;
        private readonly Subject<LogEntry> _added = new();
        private readonly object _gate = new();
        private bool _disposed;

        public LogBuffer(int capacity = DefaultCapacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));

            Capacity = capacity;
            _entries = new Queue<LogEntry>(capacity);
        }

        /// <summary>保持できる最大件数</summary>
        public int Capacity { get; }

        public int Count
        {
            get
            {
                lock (_gate)
                    return _entries.Count;
            }
        }

        /// <summary>ログが1件追加されるたびに流れる</summary>
        public Observable<LogEntry> Added => _added;

        /// <summary>ログを1件追加する。容量超過分は古いものから捨てる</summary>
        public void Add(LogEntry entry)
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                while (_entries.Count >= Capacity)
                    _entries.Dequeue();
                _entries.Enqueue(entry);
            }

            _added.OnNext(entry);
        }

        /// <summary>保持中のログを古い順のコピーとして返す</summary>
        public IReadOnlyList<LogEntry> Snapshot()
        {
            lock (_gate)
                return _entries.ToArray();
        }

        public void Clear()
        {
            lock (_gate)
                _entries.Clear();
        }

        public void Dispose()
        {
            lock (_gate)
                _disposed = true;
            _added.Dispose();
        }
    }
}
