using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Logging
{
    public sealed class LogBuffer : IDisposable
    {
        public const int DefaultCapacity = 512;

        private readonly Queue<LogEntry> _entries;
        private readonly Subject<LogEntry> _added = new();
        private readonly Subject<Unit> _cleared = new();
        private readonly object _gate = new();
        private bool _disposed;

        public LogBuffer(int capacity = DefaultCapacity)
        {
            if (capacity <= 0)
                throw new ArgumentOutOfRangeException(nameof(capacity));

            Capacity = capacity;
            _entries = new Queue<LogEntry>(capacity);
        }

        public int Capacity { get; }

        public int Count
        {
            get
            {
                lock (_gate)
                    return _entries.Count;
            }
        }

        public Observable<LogEntry> Added => _added;

        public Observable<Unit> Cleared => _cleared;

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

            // 購読者の再入でデッドロックしないようロックの外で通知する
            _added.OnNext(entry);
        }

        public IReadOnlyList<LogEntry> GetSnapshot()
        {
            lock (_gate)
                return _entries.ToArray();
        }

        public void Clear()
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                _entries.Clear();
            }

            _cleared.OnNext(Unit.Default);
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                    return;

                _disposed = true;
            }

            _added.OnCompleted();
            _added.Dispose();
            _cleared.OnCompleted();
            _cleared.Dispose();
        }
    }
}
