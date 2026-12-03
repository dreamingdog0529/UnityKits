using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    public enum EvidenceEntryKind
    {
        OperationSubmitted,
        SideEffectCompleted,
        OperationCompleted,
        StatePublished,
        TopologyChanged,
        CoverageGap,
    }

    public sealed class EvidenceEntry
    {
        internal EvidenceEntry(long sequence, long tick, EvidenceEntryKind kind, OperationId? operationId, string? nodeId, string? capability, OutcomeKind? outcome, string? reason, IReadOnlyDictionary<string, StateValue>? values, ContentHash? stateHash, string? documentId, string? detail)
        {
            Sequence = sequence;
            Tick = tick;
            Kind = kind;
            OperationId = operationId;
            NodeId = nodeId;
            Capability = capability;
            Outcome = outcome;
            Reason = reason;
            Values = values ?? Guard.CopyValues(null);
            StateHash = stateHash;
            DocumentId = documentId;
            Detail = detail;
        }

        public long Sequence { get; }

        public long Tick { get; }

        public EvidenceEntryKind Kind { get; }

        public OperationId? OperationId { get; }

        public string? NodeId { get; }

        public string? Capability { get; }

        public OutcomeKind? Outcome { get; }

        public string? Reason { get; }

        public IReadOnlyDictionary<string, StateValue> Values { get; }

        public ContentHash? StateHash { get; }

        public string? DocumentId { get; }

        public string? Detail { get; }
    }

    public interface IKernelObserver
    {
        void OnEntry(EvidenceEntry entry);
    }
}
