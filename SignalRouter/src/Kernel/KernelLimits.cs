using System;

namespace SignalRouter.Kernel
{
    internal sealed class KernelLimits
    {
        public KernelLimits(int mailboxControlCapacity = 4096, int mailboxMaxOutstandingPostFenceOperations = 64, int mailboxMutationCapacity = 256, int sourcePublicationCapacity = 512, int sourcePublicationAggregateBytes = 16 * 1024 * 1024, int sourcePublicationPendingPerSource = 16, int recoveryIndexPendingCapacity = 4096, int recoveryIndexTerminalCapacity = 4096, long recoveryIndexTerminalRetentionLogicalTime = 300, int traceRingCapacity = 8192, int traceRingByteCapacity = 4 * 1024 * 1024, int maxArmedWaits = 256, int maxContinuationsPerParent = 32, int maxRegisteredPredicateContracts = 1024, int observationBudgetBytes = 256 * 1024, int observationBudgetNodes = 2048, int maxRegisteredViewContracts = 64, int maxPinnedSnapshots = 32, int maxCompletenessEntries = 1024, int maxObservationFieldBytes = 4096, int maxMaterializationNodes = 2048, int maxMaterializationBytes = 256 * 1024, int stateStoreMaxBlobBytes = 1024 * 1024, long stateStoreMaxTotalBytes = 64L * 1024 * 1024, int timelineRetentionEntries = 128, long timelineRetentionBytes = 8L * 1024 * 1024)
        {
            if (mailboxControlCapacity < 1 || mailboxMaxOutstandingPostFenceOperations < 1 || mailboxMutationCapacity < 1 || sourcePublicationCapacity < 1 || sourcePublicationAggregateBytes < 1 || sourcePublicationPendingPerSource < 1 || recoveryIndexPendingCapacity < 1 || recoveryIndexTerminalCapacity < 1 || recoveryIndexTerminalRetentionLogicalTime < 1 || traceRingCapacity < 1 || traceRingByteCapacity < 1 || maxArmedWaits < 1 || maxContinuationsPerParent < 1 || maxRegisteredPredicateContracts < 1 || observationBudgetBytes < 1 || observationBudgetNodes < 1 || maxRegisteredViewContracts < 1 || maxPinnedSnapshots < 1 || maxCompletenessEntries < 1 || maxObservationFieldBytes < 1 || maxMaterializationNodes < 1 || maxMaterializationBytes < 1 || stateStoreMaxBlobBytes < 1 || stateStoreMaxTotalBytes < 1 || timelineRetentionEntries < 1 || timelineRetentionBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(mailboxControlCapacity), "Every bound must be positive.");
            }

            MailboxControlCapacity = mailboxControlCapacity;
            MailboxMaxOutstandingPostFenceOperations = mailboxMaxOutstandingPostFenceOperations;
            MailboxMutationCapacity = mailboxMutationCapacity;
            SourcePublicationCapacity = sourcePublicationCapacity;
            SourcePublicationAggregateBytes = sourcePublicationAggregateBytes;
            SourcePublicationPendingPerSource = sourcePublicationPendingPerSource;
            RecoveryIndexPendingCapacity = recoveryIndexPendingCapacity;
            RecoveryIndexTerminalCapacity = recoveryIndexTerminalCapacity;
            RecoveryIndexTerminalRetentionLogicalTime = recoveryIndexTerminalRetentionLogicalTime;
            TraceRingCapacity = traceRingCapacity;
            TraceRingByteCapacity = traceRingByteCapacity;
            MaxArmedWaits = maxArmedWaits;
            MaxContinuationsPerParent = maxContinuationsPerParent;
            MaxRegisteredPredicateContracts = maxRegisteredPredicateContracts;
            ObservationBudgetBytes = observationBudgetBytes;
            ObservationBudgetNodes = observationBudgetNodes;
            MaxRegisteredViewContracts = maxRegisteredViewContracts;
            MaxPinnedSnapshots = maxPinnedSnapshots;
            MaxCompletenessEntries = maxCompletenessEntries;
            MaxObservationFieldBytes = maxObservationFieldBytes;
            MaxMaterializationNodes = maxMaterializationNodes;
            MaxMaterializationBytes = maxMaterializationBytes;
            StateStoreMaxBlobBytes = stateStoreMaxBlobBytes;
            StateStoreMaxTotalBytes = stateStoreMaxTotalBytes;
            TimelineRetentionEntries = timelineRetentionEntries;
            TimelineRetentionBytes = timelineRetentionBytes;
        }

        public static KernelLimits Default { get; } = new KernelLimits();

        public int MailboxControlCapacity { get; }

        public int MailboxMaxOutstandingPostFenceOperations { get; }

        public int MailboxMutationCapacity { get; }

        public int SourcePublicationCapacity { get; }

        public int SourcePublicationAggregateBytes { get; }

        public int SourcePublicationPendingPerSource { get; }

        public int RecoveryIndexPendingCapacity { get; }

        public int RecoveryIndexTerminalCapacity { get; }

        public long RecoveryIndexTerminalRetentionLogicalTime { get; }

        public int TraceRingCapacity { get; }

        public int TraceRingByteCapacity { get; }

        public int MaxArmedWaits { get; }

        public int MaxContinuationsPerParent { get; }

        public int MaxRegisteredPredicateContracts { get; }

        public int ObservationBudgetBytes { get; }

        public int ObservationBudgetNodes { get; }

        public int MaxRegisteredViewContracts { get; }

        public int MaxPinnedSnapshots { get; }

        public int MaxCompletenessEntries { get; }

        public int MaxObservationFieldBytes { get; }

        public int MaxMaterializationNodes { get; }

        public int MaxMaterializationBytes { get; }

        public int StateStoreMaxBlobBytes { get; }

        public long StateStoreMaxTotalBytes { get; }

        public int TimelineRetentionEntries { get; }

        public long TimelineRetentionBytes { get; }
    }
}
