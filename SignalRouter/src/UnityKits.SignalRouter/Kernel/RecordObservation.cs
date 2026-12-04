using System;

namespace UnityKits.SignalRouter
{
    public sealed class RecordedObservation
    {
        public RecordedObservation(ObservationSnapshot snapshot, CanonicalStateResult canonical)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Canonical = canonical ?? throw new ArgumentNullException(nameof(canonical));
        }

        public ObservationSnapshot Snapshot { get; }

        public CanonicalStateResult Canonical { get; }
    }

    public enum LeaseAnswer
    {
        Retained,
        OverBudget,
        OverBlobBound,
        Unaddressable,
    }
}
