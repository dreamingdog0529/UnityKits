using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace UnityKits.Logging
{
    public sealed class LogBuffer
    {
        public const int DefaultCapacity = 512;

        private readonly Queue<LogEntry> _entries;
        private readonly object _gate = new();
        private LogEntry _latest;
        private bool _hasLatest;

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
            _entries = new Queue<LogEntry>(capacity);
        }

        public event Action<LogEntry>? Added;

        public event Action? Cleared;

        public int Capacity { get; }

        public int Count
        {
            get
            {
                lock (_gate)
                {
                    return _entries.Count;
                }
            }
        }

        public LogBuffer Add(LogEntry entry)
        {
            lock (_gate)
            {
                while (_entries.Count >= Capacity)
                {
                    _entries.Dequeue();
                }

                _entries.Enqueue(entry);
                _latest = entry;
                _hasLatest = true;
            }

            // 購読者の再入でデッドロックしないようロックの外で通知する
            Added?.Invoke(entry);
            return this;
        }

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

        public int CountByLevel(LogLevel level)
        {
            lock (_gate)
            {
                var count = 0;
                foreach (var entry in _entries)
                {
                    if (entry.Level == level)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public IReadOnlyList<LogEntry> GetSnapshot()
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }

        public IReadOnlyList<LogEntry> GetSnapshot(LogLevel minimumLevel)
        {
            if (minimumLevel == LogLevel.None)
            {
                return Array.Empty<LogEntry>();
            }

            lock (_gate)
            {
                var list = new List<LogEntry>(_entries.Count);
                foreach (var entry in _entries)
                {
                    if (entry.Level != LogLevel.None && entry.Level >= minimumLevel)
                    {
                        list.Add(entry);
                    }
                }

                return list;
            }
        }

        public string FormatSnapshot(LogLevel minimumLevel = LogLevel.Trace)
        {
            var builder = new StringBuilder();
            using var writer = new StringWriter(builder, CultureInfo.InvariantCulture);
            WriteTo(writer, minimumLevel);
            return builder.ToString();
        }

        public void WriteTo(TextWriter writer, LogLevel minimumLevel = LogLevel.Trace)
        {
            if (writer is null)
            {
                throw new ArgumentNullException(nameof(writer));
            }

            var snapshot = minimumLevel == LogLevel.Trace ? GetSnapshot() : GetSnapshot(minimumLevel);
            for (var i = 0; i < snapshot.Count; i++)
            {
                var entry = snapshot[i];
                writer.Write('[');
                writer.Write(entry.Timestamp.ToString("O", CultureInfo.InvariantCulture));
                writer.Write("] [");
                writer.Write(entry.Level);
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

        public LogBuffer Clear()
        {
            lock (_gate)
            {
                _entries.Clear();
                _latest = default;
                _hasLatest = false;
            }

            Cleared?.Invoke();
            return this;
        }
    }
}
