using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public enum StaticReplayHazardKind
    {
        OutcomeUnknownShape,

        ContaminatedEffect,

        DuringEffectCancellation,

        CancelledAfterEffectTerminal,

        PredicateResolutionNotSatisfied,
    }

    public sealed class StaticReplayHazard : IEquatable<StaticReplayHazard>
    {
        public StaticReplayHazard(StaticReplayHazardKind kind, EvidenceSequence position, RequestId? request = null, OperationId? operation = null, OutcomeReason? reason = null)
        {
            if (reason.HasValue && reason.Value.IsDefault)
            {
                throw new ArgumentException("A present reason must be non-default.", nameof(reason));
            }

            Kind = kind;
            Position = position;
            Request = request;
            Operation = operation;
            Reason = reason;
        }

        public StaticReplayHazardKind Kind { get; }

        public EvidenceSequence Position { get; }

        public RequestId? Request { get; }

        public OperationId? Operation { get; }

        public OutcomeReason? Reason { get; }

        public bool Equals(StaticReplayHazard? other) => other != null && Kind == other.Kind && Position.Equals(other.Position) && Nullable.Equals(Request, other.Request) && Nullable.Equals(Operation, other.Operation) && Nullable.Equals(Reason, other.Reason);

        public override bool Equals(object? obj) => Equals(obj as StaticReplayHazard);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes((int)Kind, Position.GetHashCode());
            hash = ContractGrammar.CombineHashes(hash, Request?.GetHashCode() ?? 0);
            hash = ContractGrammar.CombineHashes(hash, Operation?.GetHashCode() ?? 0);
            return ContractGrammar.CombineHashes(hash, Reason?.GetHashCode() ?? 0);
        }

        public override string ToString() => $"{Kind}@{Position}";
    }
}
