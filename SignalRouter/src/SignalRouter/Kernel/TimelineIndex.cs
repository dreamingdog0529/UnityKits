using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter
{
    public sealed class TimelineEntry
    {
        public TimelineEntry(long sequence, long revision, Digest contentDigest, string viewId, string domain, string scope, long? causedBy, bool precededByGap, string viewVersion = ContractGrammar.DefaultVersion)
        {
            Sequence = sequence;
            Revision = revision;
            ContentDigest = contentDigest;
            ViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId));
            ViewVersion = ContractGrammar.ValidateVersion(viewVersion, nameof(viewVersion));
            Domain = ContractGrammar.ValidateIdentifier(domain, nameof(domain));
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            CausedBy = causedBy;
            PrecededByGap = precededByGap;
        }

        public long Sequence { get; }

        public long Revision { get; }

        public Digest ContentDigest { get; }

        public string ViewId { get; }

        public string ViewVersion { get; }

        public string Domain { get; }

        public string Scope { get; }

        public long? CausedBy { get; }

        public bool PrecededByGap { get; }
    }

    public sealed class TimelineIndex
    {
        private readonly StateStore _store;
        private readonly ResolvedKernelConfiguration _options;
        private readonly LinkedList<TimelineEntry> _entries = new LinkedList<TimelineEntry>();
        private readonly object _gate = new object();
        private long _droppedCount;

        internal TimelineIndex(StateStore store, ResolvedKernelConfiguration options)
        {
            _store = store;
            _options = options;
        }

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

        public long DroppedCount
        {
            get
            {
                lock (_gate)
                {
                    return _droppedCount;
                }
            }
        }

        public ImmutableArray<TimelineEntry> Entries()
        {
            lock (_gate)
            {
                return ImmutableArray.CreateRange(_entries);
            }
        }

        public bool TryRead(TimelineEntry entry, Principal principal, out ObservationSnapshot? snapshot)
        {
            if (entry == null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            if (principal == null)
            {
                throw new ArgumentNullException(nameof(principal));
            }

            if (!_options.TryResolveDomain(principal, out var domain) || !string.Equals(domain, entry.Domain, StringComparison.Ordinal))
            {
                snapshot = null;
                return false;
            }

            lock (_gate)
            {
                if (_store.TryGet(entry.Domain, entry.ContentDigest, out var blob))
                {
                    snapshot = blob;
                    return true;
                }

                snapshot = null;
                return false;
            }
        }

        internal bool TryAppend(TimelineEntry entry, ObservationSnapshot blob, int exactBytes)
        {
            lock (_gate)
            {
                while (_entries.Count >= _options.Limits.TimelineRetentionEntries)
                {
                    EvictOldestUnlocked();
                }

                while (true)
                {
                    var answer = _store.TryPut(entry.Domain, entry.ContentDigest, blob, exactBytes);
                    if (answer == PutAnswer.Retained)
                    {
                        _store.TryPin(entry.Domain, entry.ContentDigest, LeaseOwner.Timeline);
                        _entries.AddLast(entry);
                        return true;
                    }

                    if (answer == PutAnswer.OverBlobBound || _entries.Count == 0)
                    {
                        return false;
                    }

                    EvictOldestUnlocked();
                }
            }
        }

        internal void Clear()
        {
            lock (_gate)
            {
                _entries.Clear();
            }
        }

        internal bool TryEvictOldest()
        {
            lock (_gate)
            {
                if (_entries.Count == 0)
                {
                    return false;
                }

                EvictOldestUnlocked();
                return true;
            }
        }

        private void EvictOldestUnlocked()
        {
            var oldest = _entries.First!.Value;
            _entries.RemoveFirst();
            _store.Release(oldest.Domain, oldest.ContentDigest, LeaseOwner.Timeline);
            _droppedCount++;
        }
    }
}
