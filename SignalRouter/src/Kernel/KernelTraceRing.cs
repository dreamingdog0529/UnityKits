using System;
using System.Collections.Generic;
using System.Globalization;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public sealed class KernelTraceRing
    {
        private readonly struct TraceEntry
        {
            internal TraceEntry(
                EventKind kind,
                RuntimeIncarnationId incarnation,
                EventCausation causation,
                RequestId? request,
                OperationId? operation,
                LogicalOrder? order,
                SourceRevision? revision,
                string? detailCode,
                int gapDroppedCount,
                int estimatedBytes
            )
            {
                Kind = kind;
                Incarnation = incarnation;
                Causation = causation;
                Request = request;
                Operation = operation;
                Order = order;
                Revision = revision;
                DetailCode = detailCode;
                GapDroppedCount = gapDroppedCount;
                EstimatedBytes = estimatedBytes;
            }

            internal EventKind Kind { get; }

            internal RuntimeIncarnationId Incarnation { get; }

            internal EventCausation Causation { get; }

            internal RequestId? Request { get; }

            internal OperationId? Operation { get; }

            internal LogicalOrder? Order { get; }

            internal SourceRevision? Revision { get; }

            internal string? DetailCode { get; }

            internal int GapDroppedCount { get; }

            internal int EstimatedBytes { get; }
        }

        private const int GapReservedBytes = 96;

        private static readonly EventKind _traceGapKind = EventKind.TraceGap;

        private readonly object _gate = new object();
        private readonly TraceEntry[] _slots;
        private readonly int _capacity;
        private readonly int _byteCapacity;
        private int _head;
        private int _count;
        private int _approximateBytes;
        private long _totalDropped;

        public KernelTraceRing(int capacity, int byteCapacity)
        {
            if (capacity < 2)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    "The ring holds at least an event and a gap marker."
                );
            }

            if (byteCapacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(byteCapacity));
            }

            this._capacity = capacity;
            this._byteCapacity = byteCapacity;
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

            Emit(
                semanticEvent.Kind,
                semanticEvent.Incarnation,
                semanticEvent.Causation,
                semanticEvent.Request,
                semanticEvent.Operation,
                semanticEvent.Order,
                semanticEvent.Revision,
                semanticEvent.DetailCode
            );
        }

        internal void Emit(
            EventKind kind,
            RuntimeIncarnationId incarnation,
            EventCausation causation,
            RequestId? request = null,
            OperationId? operation = null,
            LogicalOrder? order = null,
            SourceRevision? revision = null,
            string? detailCode = null
        )
        {
            if (kind.IsDefault)
            {
                throw new ArgumentException("Event requires a non-default kind.", nameof(kind));
            }

            if (incarnation.IsDefault)
            {
                throw new ArgumentException(
                    "Event requires a non-default incarnation.",
                    nameof(incarnation)
                );
            }

            if (detailCode != null)
            {
                ContractGrammar.ValidateCode(detailCode, nameof(detailCode));
            }

            var estimated = EstimateBytes(kind, incarnation, detailCode?.Length ?? 0);
            lock (_gate)
            {
                // 新しいイベントを含めた仮想の状態に対して、書く前に追い出します。
                // 以前の「入れてから追い出す」やり方と同じ不動点になります（到着時点で
                // 上限を超えている場合は、上限より1つ下まで追い出すので、ギャップ
                // マーカー自体がリングを上限の向こうへ押し出すことはありません。
                // いちばん新しいイベントは必ず生き残ります）。
                var virtualCount = _count + 1;
                var virtualBytes = _approximateBytes + estimated;
                var overLimit = virtualCount > _capacity || virtualBytes > _byteCapacity;
                var droppedNow = 0;
                while (
                    overLimit
                    && (
                        virtualCount > _capacity - 1
                        || virtualBytes > _byteCapacity - GapReservedBytes
                    )
                )
                {
                    if (virtualCount == 1)
                    {
                        break;
                    }

                    ref var evicted = ref _slots[_head];
                    virtualBytes -= evicted.EstimatedBytes;

                    // 以前と同じく、種類で判断します。公開 API 経由で呼び出し側が
                    // 発行した TraceGap も帳簿上のもので、数えられる欠落にはなりません。
                    if (!evicted.Kind.Equals(_traceGapKind))
                    {
                        droppedNow++;
                    }

                    evicted = default; // 文字列への参照を手放します
                    _head = (_head + 1) % _capacity;
                    virtualCount--;
                }

                _count = virtualCount - 1;
                _approximateBytes = virtualBytes - estimated;

                if (droppedNow > 0)
                {
                    _totalDropped += droppedNow;
                    var gap = new TraceEntry(
                        EventKind.TraceGap,
                        incarnation,
                        EventCausation.None,
                        request: null,
                        operation: null,
                        order: null,
                        revision: null,
                        detailCode: null,
                        gapDroppedCount: droppedNow,
                        EstimateBytes(EventKind.TraceGap, incarnation, GapDetailLength(droppedNow))
                    );

                    // マーカーは欠落した地点に立ちます。保持している末尾の手前、
                    // 追い出しでちょうど空いたスロットです。
                    _head = (_head - 1 + _capacity) % _capacity;
                    _slots[_head] = gap;
                    _count++;
                    _approximateBytes += gap.EstimatedBytes;
                }

                _slots[(_head + _count) % _capacity] = new TraceEntry(
                    kind,
                    incarnation,
                    causation,
                    request,
                    operation,
                    order,
                    revision,
                    detailCode,
                    gapDroppedCount: 0,
                    estimated
                );
                _count++;
                _approximateBytes += estimated;
            }
        }

        public ValueArray<SemanticEvent> Snapshot()
        {
            lock (_gate)
            {
                var events = new List<SemanticEvent>(_count);
                for (var i = 0; i < _count; i++)
                {
                    ref var entry = ref _slots[(_head + i) % _capacity];
                    events.Add(
                        entry.GapDroppedCount > 0
                            ? new SemanticEvent(
                                entry.Kind,
                                entry.Incarnation,
                                entry.Causation,
                                detailCode: "Dropped"
                                    + entry.GapDroppedCount.ToString(CultureInfo.InvariantCulture)
                            )
                            : new SemanticEvent(
                                entry.Kind,
                                entry.Incarnation,
                                entry.Causation,
                                entry.Request,
                                entry.Operation,
                                entry.Order,
                                entry.Revision,
                                entry.DetailCode
                            )
                    );
                }

                return ValueArray<SemanticEvent>.From(events);
            }
        }

        private static int EstimateBytes(
            EventKind kind,
            RuntimeIncarnationId incarnation,
            int detailLength
        )
        {
            var bytes = 64;
            bytes += kind.Value.Length * 2;
            bytes += incarnation.Value.Length * 2;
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
