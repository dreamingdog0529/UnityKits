using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    internal readonly struct LeaseOwner : IEquatable<LeaseOwner>
    {
        private const byte OperationKind = 1;
        private const byte TimelineKind = 2;

        private readonly byte _kind;
        private readonly OperationId _operation;

        private LeaseOwner(byte kind, OperationId operation)
        {
            _kind = kind;
            _operation = operation;
        }

        internal static LeaseOwner Of(OperationId operation) => new LeaseOwner(OperationKind, operation);

        internal static LeaseOwner Timeline => new LeaseOwner(TimelineKind, default);

        public bool Equals(LeaseOwner other) => _kind == other._kind && _operation.Equals(other._operation);

        public override bool Equals(object? obj) => obj is LeaseOwner other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(_kind, _operation.GetHashCode());
    }

    internal enum PutAnswer
    {
        Retained,
        OverBlobBound,
        OverBudget,
    }

    internal sealed class StateStore
    {
        private sealed class Entry
        {
            internal Entry(ObservationSnapshot blob, int bytes, long insertOrder)
            {
                Blob = blob;
                Bytes = bytes;
                InsertOrder = insertOrder;
            }

            internal ObservationSnapshot Blob { get; }

            internal int Bytes { get; }

            internal long InsertOrder { get; }

            internal Dictionary<LeaseOwner, int> Pins { get; } = new Dictionary<LeaseOwner, int>();
        }

        private readonly struct StoreKey : IEquatable<StoreKey>
        {
            internal StoreKey(string domain, Digest digest)
            {
                Domain = domain;
                Digest = digest;
            }

            internal string Domain { get; }

            internal Digest Digest { get; }

            public bool Equals(StoreKey other) => string.Equals(Domain, other.Domain, StringComparison.Ordinal) && Digest.Equals(other.Digest);

            public override bool Equals(object? obj) => obj is StoreKey other && Equals(other);

            public override int GetHashCode() => ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Domain), Digest.GetHashCode());
        }

        private readonly Dictionary<StoreKey, Entry> _entries = new Dictionary<StoreKey, Entry>();

        // ReleaseOwnerは所有者自身のリースだけに触れる。無関係な保持blobを走査しないよう、逆向きのリースインデックスをEntry.Pinsと正確に歩調を合わせる
        private readonly Dictionary<LeaseOwner, HashSet<StoreKey>> _ownerLeases = new Dictionary<LeaseOwner, HashSet<StoreKey>>();

        private readonly int _maxBlobBytes;
        private readonly long _maxTotalBytes;
        private long _totalBytes;
        private long _insertCounter;

        internal StateStore(int maxBlobBytes, long maxTotalBytes)
        {
            _maxBlobBytes = maxBlobBytes;
            _maxTotalBytes = maxTotalBytes;
        }

        internal long TotalBytes => _totalBytes;

        internal int Count => _entries.Count;

        internal PutAnswer TryPut(string domain, Digest digest, ObservationSnapshot blob, int exactBytes)
        {
            if (exactBytes > _maxBlobBytes)
            {
                return PutAnswer.OverBlobBound;
            }

            var key = new StoreKey(domain, digest);
            if (_entries.ContainsKey(key))
            {
                return PutAnswer.Retained;
            }

            if (_totalBytes + exactBytes > _maxTotalBytes)
            {
                EvictUnpinned(_totalBytes + exactBytes - _maxTotalBytes);
                if (_totalBytes + exactBytes > _maxTotalBytes)
                {
                    return PutAnswer.OverBudget;
                }
            }

            _entries.Add(key, new Entry(blob, exactBytes, _insertCounter++));
            _totalBytes += exactBytes;
            return PutAnswer.Retained;
        }

        internal bool TryGet(string domain, Digest digest, out ObservationSnapshot blob)
        {
            if (_entries.TryGetValue(new StoreKey(domain, digest), out var entry))
            {
                blob = entry.Blob;
                return true;
            }

            blob = null!;
            return false;
        }

        internal bool TryPin(string domain, Digest digest, LeaseOwner owner)
        {
            var key = new StoreKey(domain, digest);
            if (!_entries.TryGetValue(key, out var entry))
            {
                return false;
            }

            entry.Pins.TryGetValue(owner, out var count);
            entry.Pins[owner] = count + 1;

            if (!_ownerLeases.TryGetValue(owner, out var owned))
            {
                owned = new HashSet<StoreKey>();
                _ownerLeases.Add(owner, owned);
            }

            owned.Add(key);
            return true;
        }

        internal void Release(string domain, Digest digest, LeaseOwner owner)
        {
            var key = new StoreKey(domain, digest);
            if (!_entries.TryGetValue(key, out var entry) || !entry.Pins.TryGetValue(owner, out var count))
            {
                return;
            }

            if (count <= 1)
            {
                entry.Pins.Remove(owner);
                RemoveOwnerKey(owner, key);
                if (entry.Pins.Count == 0 && _totalBytes > _maxTotalBytes)
                {
                    EvictEntry(key, entry);
                }
            }
            else
            {
                entry.Pins[owner] = count - 1;
            }
        }

        internal void Clear()
        {
            _entries.Clear();
            _ownerLeases.Clear();
            _totalBytes = 0;
        }

        internal void ReleaseOwner(LeaseOwner owner)
        {
            if (!_ownerLeases.TryGetValue(owner, out var owned))
            {
                return;
            }

            _ownerLeases.Remove(owner);
            foreach (var key in owned)
            {
                if (_entries.TryGetValue(key, out var entry))
                {
                    entry.Pins.Remove(owner);
                }
            }
        }

        private void RemoveOwnerKey(LeaseOwner owner, StoreKey key)
        {
            if (_ownerLeases.TryGetValue(owner, out var owned))
            {
                owned.Remove(key);
                if (owned.Count == 0)
                {
                    _ownerLeases.Remove(owner);
                }
            }
        }

        private void EvictUnpinned(long bytesNeeded)
        {
            var candidates = new List<KeyValuePair<StoreKey, Entry>>();
            foreach (var pair in _entries)
            {
                if (pair.Value.Pins.Count == 0)
                {
                    candidates.Add(pair);
                }
            }

            candidates.Sort((left, right) => left.Value.InsertOrder.CompareTo(right.Value.InsertOrder));
            long freed = 0;
            foreach (var candidate in candidates)
            {
                EvictEntry(candidate.Key, candidate.Value);
                freed += candidate.Value.Bytes;
                if (freed >= bytesNeeded)
                {
                    break;
                }
            }
        }

        private void EvictEntry(StoreKey key, Entry entry)
        {
            _entries.Remove(key);
            _totalBytes -= entry.Bytes;
        }
    }
}
