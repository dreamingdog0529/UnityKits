using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions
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
