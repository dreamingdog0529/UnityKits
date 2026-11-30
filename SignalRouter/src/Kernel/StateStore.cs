using System;
using System.Collections.Generic;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    internal readonly struct LeaseOwner : IEquatable<LeaseOwner>
    {
        private const byte OperationKind = 1;
        private const byte RequestKind = 2;
        private const byte TimelineKind = 3;

        private readonly byte _kind;
        private readonly OperationId _operation;
        private readonly RequestId _request;

        private LeaseOwner(byte kind, OperationId operation, RequestId request)
        {
            this._kind = kind;
            this._operation = operation;
            this._request = request;
        }

        internal static LeaseOwner Of(OperationId operation) =>
            new LeaseOwner(OperationKind, operation, default);

        internal static LeaseOwner OfRequest(RequestId request) =>
            new LeaseOwner(RequestKind, default, request);

        internal static LeaseOwner Timeline => new LeaseOwner(TimelineKind, default, default);

        public bool Equals(LeaseOwner other) =>
            _kind == other._kind
            && _operation.Equals(other._operation)
            && _request.Equals(other._request);

        public override bool Equals(object? obj) => obj is LeaseOwner other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(_kind, _operation.GetHashCode());
            return ContractGrammar.CombineHashes(hash, _request.GetHashCode());
        }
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
            internal Entry(ObservationMaterialization blob, int bytes, long insertOrder)
            {
                Blob = blob;
                Bytes = bytes;
                InsertOrder = insertOrder;
            }

            internal ObservationMaterialization Blob { get; }

            internal int Bytes { get; }

            internal long InsertOrder { get; }

            internal Dictionary<LeaseOwner, int> Pins { get; } = new Dictionary<LeaseOwner, int>();
        }

        private readonly struct StoreKey : IEquatable<StoreKey>
        {
            internal StoreKey(SecurityDomainId domain, ContentId id)
            {
                Domain = domain;
                Id = id;
            }

            internal SecurityDomainId Domain { get; }

            internal ContentId Id { get; }

            public bool Equals(StoreKey other) =>
                Domain.Equals(other.Domain) && Id.Equals(other.Id);

            public override bool Equals(object? obj) => obj is StoreKey other && Equals(other);

            public override int GetHashCode() =>
                ContractGrammar.CombineHashes(Domain.GetHashCode(), Id.GetHashCode());
        }

        private readonly Dictionary<StoreKey, Entry> _entries = new Dictionary<StoreKey, Entry>();

        // 逆向きのリースのインデックスです。所有者から、現在ピンしているキーへの対応です。
        // Entry.Pins と正確に歩調を合わせているので、ReleaseOwner が触るのはその所有者
        // 自身のリースだけです。無関係な、保持された blob を走査することは決してありません
        // （performance.md §2、比例性）。
        private readonly Dictionary<LeaseOwner, HashSet<StoreKey>> _ownerLeases =
            new Dictionary<LeaseOwner, HashSet<StoreKey>>();

        private readonly int _maxBlobBytes;
        private readonly long _maxTotalBytes;
        private long _totalBytes;
        private long _insertCounter;

        internal StateStore(int maxBlobBytes, long maxTotalBytes)
        {
            this._maxBlobBytes = maxBlobBytes;
            this._maxTotalBytes = maxTotalBytes;
        }

        internal long TotalBytes => _totalBytes;

        internal int Count => _entries.Count;

        internal PutAnswer TryPut(
            SecurityDomainId domain,
            ContentId id,
            ObservationMaterialization blob,
            int exactBytes
        )
        {
            if (exactBytes > _maxBlobBytes)
            {
                return PutAnswer.OverBlobBound;
            }

            var key = new StoreKey(domain, id);
            if (_entries.ContainsKey(key))
            {
                // 内容によって冪等です。アドレスはバイト列から導かれます。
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

        internal bool TryGet(
            SecurityDomainId domain,
            ContentId id,
            out ObservationMaterialization blob
        )
        {
            if (_entries.TryGetValue(new StoreKey(domain, id), out var entry))
            {
                blob = entry.Blob;
                return true;
            }

            // ドメインをまたいだ探索には、ミスとまったく同じように答えます（observation-state.md §5）。
            blob = null!;
            return false;
        }

        internal bool Contains(SecurityDomainId domain, ContentId id) =>
            _entries.ContainsKey(new StoreKey(domain, id));

        internal bool IsPinned(SecurityDomainId domain, ContentId id) =>
            _entries.TryGetValue(new StoreKey(domain, id), out var entry) && entry.Pins.Count > 0;

        internal bool TryPin(SecurityDomainId domain, ContentId id, LeaseOwner owner)
        {
            var key = new StoreKey(domain, id);
            if (!_entries.TryGetValue(key, out var entry))
            {
                return false;
            }

            entry.Pins.TryGetValue(owner, out var count);
            entry.Pins[owner] = count + 1;
            if (count == 0)
            {
                if (!_ownerLeases.TryGetValue(owner, out var keys))
                {
                    keys = new HashSet<StoreKey>();
                    _ownerLeases.Add(owner, keys);
                }

                keys.Add(key);
            }

            return true;
        }

        internal void Release(SecurityDomainId domain, ContentId id, LeaseOwner owner)
        {
            var key = new StoreKey(domain, id);
            if (
                !_entries.TryGetValue(key, out var entry)
                || !entry.Pins.TryGetValue(owner, out var count)
            )
            {
                return;
            }

            if (count <= 1)
            {
                entry.Pins.Remove(owner);
                DropLease(owner, key);
            }
            else
            {
                entry.Pins[owner] = count - 1;
            }
        }

        internal void ReleaseOwner(LeaseOwner owner)
        {
            if (!_ownerLeases.TryGetValue(owner, out var keys))
            {
                return;
            }

            foreach (var key in keys)
            {
                if (_entries.TryGetValue(key, out var entry))
                {
                    entry.Pins.Remove(owner);
                }
            }

            _ownerLeases.Remove(owner);
        }

        internal void Clear()
        {
            _entries.Clear();
            _ownerLeases.Clear();
            _totalBytes = 0;
        }

        private void DropLease(LeaseOwner owner, StoreKey key)
        {
            if (_ownerLeases.TryGetValue(owner, out var keys))
            {
                keys.Remove(key);
                if (keys.Count == 0)
                {
                    _ownerLeases.Remove(owner);
                }
            }
        }

        private void EvictUnpinned(long bytesNeeded)
        {
            var evictable = new List<KeyValuePair<StoreKey, Entry>>();
            foreach (var pair in _entries)
            {
                if (pair.Value.Pins.Count == 0)
                {
                    evictable.Add(pair);
                }
            }

            evictable.Sort(
                (left, right) => left.Value.InsertOrder.CompareTo(right.Value.InsertOrder)
            );
            var freed = 0L;
            foreach (var pair in evictable)
            {
                if (freed >= bytesNeeded)
                {
                    break;
                }

                _entries.Remove(pair.Key);
                _totalBytes -= pair.Value.Bytes;
                freed += pair.Value.Bytes;
            }
        }
    }
}
