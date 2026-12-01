using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public sealed class TimelineEntry
    {
        internal TimelineEntry(
            SourceRevision revision,
            ContentId contentId,
            LogicalOrder? causingOrder,
            bool afterGap,
            long logicalTime,
            ulong entrySequence
        )
        {
            Revision = revision;
            ContentId = contentId;
            CausingOrder = causingOrder;
            AfterGap = afterGap;
            LogicalTime = logicalTime;
            EntrySequence = entrySequence;
        }

        public SourceRevision Revision { get; }

        public ContentId ContentId { get; }

        public LogicalOrder? CausingOrder { get; }

        public bool AfterGap { get; }

        public long LogicalTime { get; }

        public ulong EntrySequence { get; }
    }

    public sealed class TimelineIndex
    {
        private sealed class Retained
        {
            internal Retained(TimelineEntry entry, int blobBytes)
            {
                Entry = entry;
                BlobBytes = blobBytes;
            }

            internal TimelineEntry Entry { get; }

            internal int BlobBytes { get; }
        }

        private readonly object _gate = new object();
        private readonly List<Retained> _retained = new List<Retained>();
        private readonly StateStore _store;
        private readonly KernelOptions _options;
        private long _retainedBytes;

        internal TimelineIndex(StateStore store, KernelOptions options)
        {
            this._store = store;
            this._options = options;
        }

        public ValueArray<TimelineEntry> Snapshot(Principal principal)
        {
            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            if (
                !_options.TryResolveDomain(principal, out var domain)
                || !domain.Equals(_options.RecordDomain)
            )
            {
                return ValueArray<TimelineEntry>.Empty;
            }

            lock (_gate)
            {
                var entries = new List<TimelineEntry>(_retained.Count);
                foreach (var item in _retained)
                {
                    entries.Add(item.Entry);
                }

                return ValueArray<TimelineEntry>.From(entries);
            }
        }

        internal bool Append(TimelineEntry entry, int blobBytes)
        {
            lock (_gate)
            {
                var added = new Retained(entry, blobBytes);
                _retained.Add(added);
                _retainedBytes += blobBytes;
                while (
                    _retained.Count > _options.TimelineRetentionEntries
                    || _retainedBytes > _options.TimelineRetentionBytes
                )
                {
                    EvictOldestLocked();
                    if (_retained.Count == 0)
                    {
                        return false;
                    }
                }

                return _retained.Contains(added);
            }
        }

        internal bool TryEvictOldest()
        {
            lock (_gate)
            {
                if (_retained.Count == 0)
                {
                    return false;
                }

                EvictOldestLocked();
                return true;
            }
        }

        internal void Clear()
        {
            lock (_gate)
            {
                while (_retained.Count > 0)
                {
                    EvictOldestLocked();
                }
            }
        }

        private void EvictOldestLocked()
        {
            var oldest = _retained[0];
            _retained.RemoveAt(0);
            _retainedBytes -= oldest.BlobBytes;
            _store.Release(_options.RecordDomain, oldest.Entry.ContentId, LeaseOwner.Timeline);
        }
    }
}
