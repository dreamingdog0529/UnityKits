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

        private static readonly EventKind TraceGapKind = EventKind.TraceGap;

        private readonly object gate = new object();
        private readonly TraceEntry[] slots;
        private readonly int capacity;
        private readonly int byteCapacity;
        private int head;
        private int count;
        private int approximateBytes;
        private long totalDropped;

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

            this.capacity = capacity;
            this.byteCapacity = byteCapacity;
            slots = new TraceEntry[capacity];
        }

        public long TotalDropped
        {
            get
            {
                lock (gate)
                {
                    return totalDropped;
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
            lock (gate)
            {
                // 新しいイベントを含めた仮想の状態に対して、書く前に追い出します。
                // 以前の「入れてから追い出す」やり方と同じ不動点になります（到着時点で
                // 上限を超えている場合は、上限より1つ下まで追い出すので、ギャップ
                // マーカー自体がリングを上限の向こうへ押し出すことはありません。
                // いちばん新しいイベントは必ず生き残ります）。
                var virtualCount = count + 1;
                var virtualBytes = approximateBytes + estimated;
                var overLimit = virtualCount > capacity || virtualBytes > byteCapacity;
                var droppedNow = 0;
                while (
                    overLimit
                    && (
                        virtualCount > capacity - 1
                        || virtualBytes > byteCapacity - GapReservedBytes
                    )
                )
                {
                    if (virtualCount == 1)
                    {
                        break;
                    }

                    ref var evicted = ref slots[head];
                    virtualBytes -= evicted.EstimatedBytes;

                    // 以前と同じく、種類で判断します。公開 API 経由で呼び出し側が
                    // 発行した TraceGap も帳簿上のもので、数えられる欠落にはなりません。
                    if (!evicted.Kind.Equals(TraceGapKind))
                    {
                        droppedNow++;
                    }

                    evicted = default; // 文字列への参照を手放します
                    head = (head + 1) % capacity;
                    virtualCount--;
                }

                count = virtualCount - 1;
                approximateBytes = virtualBytes - estimated;

                if (droppedNow > 0)
                {
                    totalDropped += droppedNow;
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
                    head = (head - 1 + capacity) % capacity;
                    slots[head] = gap;
                    count++;
                    approximateBytes += gap.EstimatedBytes;
                }

                slots[(head + count) % capacity] = new TraceEntry(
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
                count++;
                approximateBytes += estimated;
            }
        }

        public ValueArray<SemanticEvent> Snapshot()
        {
            lock (gate)
            {
                var events = new List<SemanticEvent>(count);
                for (var i = 0; i < count; i++)
                {
                    ref var entry = ref slots[(head + i) % capacity];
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
