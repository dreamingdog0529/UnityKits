using System;

namespace SignalRouter.Contracts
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
        private readonly IncompleteReason _reason;

        private RecordingOutcome(RecordingOutcomeKind kind, IncompleteReason reason)
        {
            Kind = kind;
            this._reason = reason;
        }

        public static RecordingOutcome Completed =>
            new RecordingOutcome(RecordingOutcomeKind.Completed, default);

        public static RecordingOutcome Interrupted =>
            new RecordingOutcome(RecordingOutcomeKind.Interrupted, default);

        public static RecordingOutcome OpenFailed =>
            new RecordingOutcome(RecordingOutcomeKind.OpenFailed, default);

        public static RecordingOutcome Incomplete(IncompleteReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "An Incomplete outcome requires a reason.",
                    nameof(reason)
                );
            }

            return new RecordingOutcome(RecordingOutcomeKind.Incomplete, reason);
        }

        public RecordingOutcomeKind Kind { get; }

        public IncompleteReason Reason =>
            Kind == RecordingOutcomeKind.Incomplete
                ? _reason
                : throw new InvalidOperationException(
                    "Only an Incomplete outcome carries a reason."
                );

        public bool Equals(RecordingOutcome other) =>
            Kind == other.Kind && _reason.Equals(other._reason);

        public override bool Equals(object? obj) => obj is RecordingOutcome other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes((int)Kind, _reason.GetHashCode());

        public override string ToString() =>
            Kind == RecordingOutcomeKind.Incomplete ? $"Incomplete({_reason})" : Kind.ToString();

        public static bool operator ==(RecordingOutcome left, RecordingOutcome right) =>
            left.Equals(right);

        public static bool operator !=(RecordingOutcome left, RecordingOutcome right) =>
            !left.Equals(right);
    }
}
