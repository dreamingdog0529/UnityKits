using System;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Contracts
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
        public ArtifactFacts(bool baseSnapshotDurable, ImmutableArray<EvidenceCut> cuts, bool externalIntegrityFailure = false)
        {
            BaseSnapshotDurable = baseSnapshotDurable;
            Cuts = cuts;
            ExternalIntegrityFailure = externalIntegrityFailure;
        }

        public bool BaseSnapshotDurable { get; }

        public ImmutableArray<EvidenceCut> Cuts { get; }

        public bool ExternalIntegrityFailure { get; }
    }
}
