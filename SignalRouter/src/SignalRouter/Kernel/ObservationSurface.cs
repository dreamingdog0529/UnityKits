using System;
using UnityKits.SignalRouter.Adapters;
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
        public PinnedSnapshot(ObservationSnapshot snapshot, ObservationMaterialization materialization)
        {
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Materialization = materialization ?? throw new ArgumentNullException(nameof(materialization));
            Lookup = new MaterializationLookup(materialization);
        }

        public ObservationSnapshot Snapshot { get; }

        public ObservationMaterialization Materialization { get; }

        public IObservationLookup Lookup { get; }
    }
}
