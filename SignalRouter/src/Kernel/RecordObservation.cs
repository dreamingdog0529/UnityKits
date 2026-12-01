using System;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public sealed class RecordMaterialization
    {
        internal RecordMaterialization(
            ObservationSnapshot snapshot,
            ObservationMaterialization materialization,
            CanonicalStateResult canonical
        )
        {
            Snapshot = snapshot;
            Materialization = materialization;
            Canonical = canonical;
        }

        public ObservationSnapshot Snapshot { get; }

        public ObservationMaterialization Materialization { get; }

        public CanonicalStateResult Canonical { get; }
    }

    public enum LeaseAnswer
    {
        Retained,
        OverBudget,
        OverBlobBound,
        Unaddressable,
    }

    public interface IRecordObservationServices
    {
        bool CanAddress { get; }

        bool TryMaterializeView(
            ViewContractRef view,
            string scope,
            SourceRevision? expectedBasis,
            out RecordMaterialization? materialization,
            out bool basisMismatch
        );

        LeaseAnswer TryLease(RecordMaterialization materialization, OperationId recording);

        bool TryGetAfterMaterialization(
            RequestId request,
            out RecordMaterialization? materialization
        );

        RecordingCatalog SnapshotCatalog();

        bool RecordViewIsRevisionPure { get; }

        void ReleaseLease(ContentId id, OperationId recording);

        void ReleaseRecording(OperationId recording);
    }
}
