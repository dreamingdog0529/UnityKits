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

        private readonly byte kind;
        private readonly OperationId operation;
        private readonly RequestId request;

        private LeaseOwner(byte kind, OperationId operation, RequestId request)
        {
            this.kind = kind;
            this.operation = operation;
            this.request = request;
        }

        internal static LeaseOwner Of(OperationId operation) =>
            new LeaseOwner(OperationKind, operation, default);

        internal static LeaseOwner OfRequest(RequestId request) =>
            new LeaseOwner(RequestKind, default, request);

        internal static LeaseOwner Timeline => new LeaseOwner(TimelineKind, default, default);

        public bool Equals(LeaseOwner other) =>
            kind == other.kind
            && operation.Equals(other.operation)
            && request.Equals(other.request);

        public override bool Equals(object? obj) => obj is LeaseOwner other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(kind, operation.GetHashCode());
            return ContractGrammar.CombineHashes(hash, request.GetHashCode());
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

        private readonly Dictionary<StoreKey, Entry> entries = new Dictionary<StoreKey, Entry>();

        // 逆向きのリースのインデックスです。所有者から、現在ピンしているキーへの対応です。
        // Entry.Pins と正確に歩調を合わせているので、ReleaseOwner が触るのはその所有者
        // 自身のリースだけです。無関係な、保持された blob を走査することは決してありません
        // （performance.md §2、比例性）。
        private readonly Dictionary<LeaseOwner, HashSet<StoreKey>> ownerLeases =
            new Dictionary<LeaseOwner, HashSet<StoreKey>>();

        private readonly int maxBlobBytes;
        private readonly long maxTotalBytes;
        private long totalBytes;
        private long insertCounter;

        internal StateStore(int maxBlobBytes, long maxTotalBytes)
        {
            this.maxBlobBytes = maxBlobBytes;
            this.maxTotalBytes = maxTotalBytes;
        }

        internal long TotalBytes => totalBytes;

        internal int Count => entries.Count;

        internal PutAnswer TryPut(
            SecurityDomainId domain,
            ContentId id,
            ObservationMaterialization blob,
            int exactBytes
        )
        {
            if (exactBytes > maxBlobBytes)
            {
                return PutAnswer.OverBlobBound;
            }

            var key = new StoreKey(domain, id);
            if (entries.ContainsKey(key))
            {
                // 内容によって冪等です。アドレスはバイト列から導かれます。
                return PutAnswer.Retained;
            }

            if (totalBytes + exactBytes > maxTotalBytes)
            {
                EvictUnpinned(totalBytes + exactBytes - maxTotalBytes);
                if (totalBytes + exactBytes > maxTotalBytes)
                {
                    return PutAnswer.OverBudget;
                }
            }

            entries.Add(key, new Entry(blob, exactBytes, insertCounter++));
            totalBytes += exactBytes;
            return PutAnswer.Retained;
        }

        internal bool TryGet(
            SecurityDomainId domain,
            ContentId id,
            out ObservationMaterialization blob
        )
        {
            if (entries.TryGetValue(new StoreKey(domain, id), out var entry))
            {
                blob = entry.Blob;
                return true;
            }

            // ドメインをまたいだ探索には、ミスとまったく同じように答えます（observation-state.md §5）。
            blob = null!;
            return false;
        }

        internal bool Contains(SecurityDomainId domain, ContentId id) =>
            entries.ContainsKey(new StoreKey(domain, id));

        internal bool IsPinned(SecurityDomainId domain, ContentId id) =>
            entries.TryGetValue(new StoreKey(domain, id), out var entry) && entry.Pins.Count > 0;

        internal bool TryPin(SecurityDomainId domain, ContentId id, LeaseOwner owner)
        {
            var key = new StoreKey(domain, id);
            if (!entries.TryGetValue(key, out var entry))
            {
                return false;
            }

            entry.Pins.TryGetValue(owner, out var count);
            entry.Pins[owner] = count + 1;
            if (count == 0)
            {
                if (!ownerLeases.TryGetValue(owner, out var keys))
                {
                    keys = new HashSet<StoreKey>();
                    ownerLeases.Add(owner, keys);
                }

                keys.Add(key);
            }

            return true;
        }

        internal void Release(SecurityDomainId domain, ContentId id, LeaseOwner owner)
        {
            var key = new StoreKey(domain, id);
            if (
                !entries.TryGetValue(key, out var entry)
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
            if (!ownerLeases.TryGetValue(owner, out var keys))
            {
                return;
            }

            foreach (var key in keys)
            {
                if (entries.TryGetValue(key, out var entry))
                {
                    entry.Pins.Remove(owner);
                }
            }

            ownerLeases.Remove(owner);
        }

        internal void Clear()
        {
            entries.Clear();
            ownerLeases.Clear();
            totalBytes = 0;
        }

        private void DropLease(LeaseOwner owner, StoreKey key)
        {
            if (ownerLeases.TryGetValue(owner, out var keys))
            {
                keys.Remove(key);
                if (keys.Count == 0)
                {
                    ownerLeases.Remove(owner);
                }
            }
        }

        private void EvictUnpinned(long bytesNeeded)
        {
            var evictable = new List<KeyValuePair<StoreKey, Entry>>();
            foreach (var pair in entries)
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

                entries.Remove(pair.Key);
                totalBytes -= pair.Value.Bytes;
                freed += pair.Value.Bytes;
            }
        }
    }
}
