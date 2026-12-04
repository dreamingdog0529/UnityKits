using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    public sealed class KernelTraceRing
    {
        private readonly struct TraceEntry
        {
            internal TraceEntry(EventKind kind, string instanceId, EventCausation causation, OperationId? operation, long? logicalOrder, long? revision, string? detailCode, int gapDroppedCount, int estimatedBytes)
            {
                Kind = kind;
                InstanceId = instanceId;
                Causation = causation;
                Operation = operation;
                LogicalOrder = logicalOrder;
                Revision = revision;
                DetailCode = detailCode;
                GapDroppedCount = gapDroppedCount;
                EstimatedBytes = estimatedBytes;
            }

            internal EventKind Kind { get; }

            internal string InstanceId { get; }

            internal EventCausation Causation { get; }

            internal OperationId? Operation { get; }

            internal long? LogicalOrder { get; }

            internal long? Revision { get; }

            internal string? DetailCode { get; }

            internal int GapDroppedCount { get; }

            internal int EstimatedBytes { get; }
        }

        private const int GapReservedBytes = 128;

        private static readonly EventKind _traceGapKind = EventKind.TraceGap;

        private readonly object _gate = new object();
        private readonly int _capacity;
        private readonly int _byteCapacity;
        private readonly TraceEntry[] _slots;
        private int _head;
        private int _count;
        private int _approximateBytes;
        private long _totalDropped;

        public KernelTraceRing(int capacity, int byteCapacity)
        {
            if (capacity < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "A trace ring requires room for at least a gap marker and one event.");
            }

            if (byteCapacity < GapReservedBytes * 2)
            {
                throw new ArgumentOutOfRangeException(nameof(byteCapacity), "Byte capacity must leave room for a gap marker and an event.");
            }

            _capacity = capacity;
            _byteCapacity = byteCapacity;
            _slots = new TraceEntry[capacity];
        }

        public long TotalDropped
        {
            get
            {
                lock (_gate)
                {
                    return _totalDropped;
                }
            }
        }

        public void Emit(SemanticEvent semanticEvent)
        {
            if (semanticEvent == null)
            {
                throw new ArgumentNullException(nameof(semanticEvent));
            }

            Emit(semanticEvent.Kind, semanticEvent.InstanceId, semanticEvent.Causation, semanticEvent.Operation, semanticEvent.LogicalOrder, semanticEvent.Revision, semanticEvent.DetailCode);
        }

        internal void Emit(EventKind kind, string instanceId, EventCausation causation, OperationId? operation = null, long? logicalOrder = null, long? revision = null, string? detailCode = null)
        {
            if (kind.IsDefault)
            {
                throw new ArgumentException("Event requires a non-default kind.", nameof(kind));
            }

            ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));

            if (detailCode != null)
            {
                ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
            }

            var estimated = EstimateBytes(kind, instanceId, detailCode?.Length ?? 0);
            lock (_gate)
            {
                var virtualCount = _count + 1;
                var virtualBytes = _approximateBytes + estimated;
                var overLimit = virtualCount > _capacity || virtualBytes > _byteCapacity;
                var droppedNow = 0;
                while (overLimit && (virtualCount > _capacity - 1 || virtualBytes > _byteCapacity - GapReservedBytes))
                {
                    if (virtualCount == 1)
                    {
                        break;
                    }

                    ref var evicted = ref _slots[_head];
                    virtualBytes -= evicted.EstimatedBytes;

                    if (!evicted.Kind.Equals(_traceGapKind))
                    {
                        droppedNow++;
                    }

                    evicted = default;
                    _head = (_head + 1) % _capacity;
                    virtualCount--;
                }

                _count = virtualCount - 1;
                _approximateBytes = virtualBytes - estimated;

                if (droppedNow > 0)
                {
                    _totalDropped += droppedNow;
                    var gap = new TraceEntry(EventKind.TraceGap, instanceId, EventCausation.None, operation: null, logicalOrder: null, revision: null, detailCode: null, gapDroppedCount: droppedNow, EstimateBytes(EventKind.TraceGap, instanceId, GapDetailLength(droppedNow)));

                    _head = (_head - 1 + _capacity) % _capacity;
                    _slots[_head] = gap;
                    _count++;
                    _approximateBytes += gap.EstimatedBytes;
                }

                _slots[(_head + _count) % _capacity] = new TraceEntry(kind, instanceId, causation, operation, logicalOrder, revision, detailCode, gapDroppedCount: 0, estimated);
                _count++;
                _approximateBytes += estimated;
            }
        }

        public ImmutableArray<SemanticEvent> Snapshot()
        {
            lock (_gate)
            {
                var events = new List<SemanticEvent>(_count);
                for (var i = 0; i < _count; i++)
                {
                    ref var entry = ref _slots[(_head + i) % _capacity];
                    events.Add(entry.GapDroppedCount > 0 ? new SemanticEvent(entry.Kind, entry.InstanceId, entry.Causation, detailCode: "Dropped" + entry.GapDroppedCount.ToString(CultureInfo.InvariantCulture)) : new SemanticEvent(entry.Kind, entry.InstanceId, entry.Causation, entry.Operation, entry.LogicalOrder, entry.Revision, entry.DetailCode));
                }

                return ImmutableArray.CreateRange(events);
            }
        }

        private static int EstimateBytes(EventKind kind, string instanceId, int detailLength)
        {
            var bytes = 64;
            bytes += kind.Value.Length * 2;
            bytes += instanceId.Length * 2;
            bytes += detailLength * 2;
            return bytes;
        }

        private static int GapDetailLength(int droppedCount)
        {
            var digits = 1;
            for (var value = droppedCount; value >= 10; value /= 10)
            {
                digits++;
            }

            return 7 + digits;
        }
    }
}
