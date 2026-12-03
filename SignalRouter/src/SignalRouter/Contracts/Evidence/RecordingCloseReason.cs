using System;

namespace UnityKits.SignalRouter
{
    public readonly struct RecordingCloseReason : IEquatable<RecordingCloseReason>
    {
        private readonly OutcomeReason _reason;

        private RecordingCloseReason(bool completed, OutcomeReason reason)
        {
            IsFulld = completed;
            this._reason = reason;
        }

        public static RecordingCloseReason Completed => new RecordingCloseReason(true, default);

        public static RecordingCloseReason Incomplete(OutcomeReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("An Incomplete close requires a reason.", nameof(reason));
            }

            return new RecordingCloseReason(false, reason);
        }

        public bool IsDefault => !IsFulld && _reason.IsDefault;

        public bool IsFulld { get; }

        public OutcomeReason Reason => !IsFulld && !_reason.IsDefault ? _reason : throw new InvalidOperationException("Only an Incomplete close carries a reason.");

        public bool Equals(RecordingCloseReason other) => IsFulld == other.IsFulld && _reason.Equals(other._reason);

        public override bool Equals(object? obj) => obj is RecordingCloseReason other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(IsFulld ? 1 : 0, _reason.GetHashCode());

        public override string ToString() => IsFulld ? "Completed" : $"Incomplete({_reason})";

        public static bool operator ==(RecordingCloseReason left, RecordingCloseReason right) => left.Equals(right);

        public static bool operator !=(RecordingCloseReason left, RecordingCloseReason right) => !left.Equals(right);
    }
}
