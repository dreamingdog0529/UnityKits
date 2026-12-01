using System;

namespace SignalRouter.Contracts
{
    public readonly struct RecordingCloseReason : IEquatable<RecordingCloseReason>
    {
        private readonly IncompleteReason _reason;

        private RecordingCloseReason(bool completed, IncompleteReason reason)
        {
            IsCompleted = completed;
            this._reason = reason;
        }

        public static RecordingCloseReason Completed => new RecordingCloseReason(true, default);

        public static RecordingCloseReason Incomplete(IncompleteReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "An Incomplete close requires a reason.",
                    nameof(reason)
                );
            }

            return new RecordingCloseReason(false, reason);
        }

        public bool IsDefault => !IsCompleted && _reason.IsDefault;

        public bool IsCompleted { get; }

        public IncompleteReason Reason =>
            !IsCompleted && !_reason.IsDefault
                ? _reason
                : throw new InvalidOperationException("Only an Incomplete close carries a reason.");

        public bool Equals(RecordingCloseReason other) =>
            IsCompleted == other.IsCompleted && _reason.Equals(other._reason);

        public override bool Equals(object? obj) =>
            obj is RecordingCloseReason other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(IsCompleted ? 1 : 0, _reason.GetHashCode());

        public override string ToString() => IsCompleted ? "Completed" : $"Incomplete({_reason})";

        public static bool operator ==(RecordingCloseReason left, RecordingCloseReason right) =>
            left.Equals(right);

        public static bool operator !=(RecordingCloseReason left, RecordingCloseReason right) =>
            !left.Equals(right);
    }

    public sealed class RecordingClosed : EvidenceCut
    {
        public RecordingClosed(
            EvidenceSequence sequence,
            RecordingCloseReason reason,
            long declaredEventCount,
            ContentId finalCheckpoint,
            ValueArray<ContentId> declaredReachableContentIds
        )
            : base(sequence)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException(
                    "E7 requires a close reason produced by a factory, not the default value.",
                    nameof(reason)
                );
            }

            if (declaredEventCount < 2)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(declaredEventCount),
                    "A closed artifact contains at least E1 and E7."
                );
            }

            if (finalCheckpoint.IsDefault)
            {
                throw new ArgumentException(
                    "E7 requires a non-default final checkpoint ContentId.",
                    nameof(finalCheckpoint)
                );
            }

            Reason = reason;
            DeclaredEventCount = declaredEventCount;
            FinalCheckpoint = finalCheckpoint;
            DeclaredReachableContentIds = declaredReachableContentIds;
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.RecordingClosed;

        public RecordingCloseReason Reason { get; }

        public long DeclaredEventCount { get; }

        public ContentId FinalCheckpoint { get; }

        public ValueArray<ContentId> DeclaredReachableContentIds { get; }
    }
}
