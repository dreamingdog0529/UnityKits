using System;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public interface ISnapshotObserver
    {
        void OnPinned(OperationId operation, PinnedSnapshot snapshot);

        void OnRefused(OperationId operation, string reasonCode);
    }

    public sealed class PinnedSnapshot
    {
        public PinnedSnapshot(ObservationSnapshot snapshot)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Lookup = new ObservationSnapshotLookup(snapshot);
        }

        public ObservationSnapshot Snapshot { get; }

        public IObservationLookup Lookup { get; }
    }
}
