using System;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
{
    public enum RecordingOutcomeKind
    {
        Completed,

        Incomplete,

        Interrupted,

        OpenFailed,
    }

    public readonly struct RecordingOutcome : IEquatable<RecordingOutcome>
    {
        private readonly OutcomeReason _reason;

        private RecordingOutcome(RecordingOutcomeKind kind, OutcomeReason reason)
        {
            Kind = kind;
            this._reason = reason;
        }

        public static RecordingOutcome Completed => new RecordingOutcome(RecordingOutcomeKind.Completed, default);

        public static RecordingOutcome Interrupted => new RecordingOutcome(RecordingOutcomeKind.Interrupted, default);

        public static RecordingOutcome OpenFailed => new RecordingOutcome(RecordingOutcomeKind.OpenFailed, default);

        public static RecordingOutcome Incomplete(OutcomeReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("An Incomplete outcome requires a reason.", nameof(reason));
            }

            return new RecordingOutcome(RecordingOutcomeKind.Incomplete, reason);
        }

        public RecordingOutcomeKind Kind { get; }

        public OutcomeReason Reason => Kind == RecordingOutcomeKind.Incomplete ? _reason : throw new InvalidOperationException("Only an Incomplete outcome carries a reason.");

        public bool Equals(RecordingOutcome other) => Kind == other.Kind && _reason.Equals(other._reason);

        public override bool Equals(object? obj) => obj is RecordingOutcome other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes((int)Kind, _reason.GetHashCode());

        public override string ToString() => Kind == RecordingOutcomeKind.Incomplete ? $"Incomplete({_reason})" : Kind.ToString();

        public static bool operator ==(RecordingOutcome left, RecordingOutcome right) => left.Equals(right);

        public static bool operator !=(RecordingOutcome left, RecordingOutcome right) => !left.Equals(right);
    }
}
