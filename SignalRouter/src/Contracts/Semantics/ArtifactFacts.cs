using System;

namespace SignalRouter.Contracts
{
    public enum ClosureCheckResult
    {
        Verified,

        MissingClose,

        EventCountMismatch,

        UnreachableContentId,

        SurplusDeclaredContentId,
    }

    public sealed class ArtifactFacts
    {
        public ArtifactFacts(
            bool baseSnapshotDurable,
            ValueArray<EvidenceCut> cuts,
            bool externalIntegrityFailure = false
        )
        {
            BaseSnapshotDurable = baseSnapshotDurable;
            Cuts = cuts;
            ExternalIntegrityFailure = externalIntegrityFailure;
        }

        public bool BaseSnapshotDurable { get; }

        public ValueArray<EvidenceCut> Cuts { get; }

        public bool ExternalIntegrityFailure { get; }
    }
}
