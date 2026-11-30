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

        private readonly object gate = new object();
        private readonly List<Retained> retained = new List<Retained>();
        private readonly StateStore store;
        private readonly KernelOptions options;
        private long retainedBytes;

        internal TimelineIndex(StateStore store, KernelOptions options)
        {
            this.store = store;
            this.options = options;
        }

        public ValueArray<TimelineEntry> Snapshot(Principal principal)
        {
            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            if (
                !options.TryResolveDomain(principal, out var domain)
                || !domain.Equals(options.RecordDomain)
            )
            {
                return ValueArray<TimelineEntry>.Empty;
            }

            lock (gate)
            {
                var entries = new List<TimelineEntry>(retained.Count);
                foreach (var item in retained)
                {
                    entries.Add(item.Entry);
                }

                return ValueArray<TimelineEntry>.From(entries);
            }
        }

        internal bool Append(TimelineEntry entry, int blobBytes)
        {
            lock (gate)
            {
                var added = new Retained(entry, blobBytes);
                retained.Add(added);
                retainedBytes += blobBytes;
                while (
                    retained.Count > options.TimelineRetentionEntries
                    || retainedBytes > options.TimelineRetentionBytes
                )
                {
                    EvictOldestLocked();
                    if (retained.Count == 0)
                    {
                        return false;
                    }
                }

                return retained.Contains(added);
            }
        }

        internal bool TryEvictOldest()
        {
            lock (gate)
            {
                if (retained.Count == 0)
                {
                    return false;
                }

                EvictOldestLocked();
                return true;
            }
        }

        internal void Clear()
        {
            lock (gate)
            {
                while (retained.Count > 0)
                {
                    EvictOldestLocked();
                }
            }
        }

        private void EvictOldestLocked()
        {
            var oldest = retained[0];
            retained.RemoveAt(0);
            retainedBytes -= oldest.BlobBytes;
            store.Release(options.RecordDomain, oldest.Entry.ContentId, LeaseOwner.Timeline);
        }
    }
}
