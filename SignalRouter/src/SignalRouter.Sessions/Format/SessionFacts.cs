using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Sessions
{
    public enum ClosureCheckResult
    {
        Verified,

        MissingClose,

        EventCountMismatch,

        UnreachableDigest,

        SurplusDeclaredDigest,
    }

    public sealed class SessionFacts
    {
        public SessionFacts(bool baseSnapshotDurable, ImmutableArray<EvidenceCheckpoint> checkpoints, bool externalIntegrityFailure = false)
        {
            BaseSnapshotDurable = baseSnapshotDurable;
            Checkpoints = checkpoints.IsDefault ? ImmutableArray<EvidenceCheckpoint>.Empty : checkpoints;
            ExternalIntegrityFailure = externalIntegrityFailure;
        }

        public bool BaseSnapshotDurable { get; }

        public ImmutableArray<EvidenceCheckpoint> Checkpoints { get; }

        public bool ExternalIntegrityFailure { get; }
    }
}
