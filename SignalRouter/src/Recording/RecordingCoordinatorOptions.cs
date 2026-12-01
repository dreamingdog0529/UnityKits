using System;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;

namespace SignalRouter.Recording
{
    public enum RecordingCapacityPolicy
    {
        CloseIncompleteOnSizeLimit = 0,
    }

    public enum ExternalMutationPolicy
    {
        BarrierContinue = 0,

        Terminate = 1,
    }

    public sealed class RecordingCoordinatorOptions
    {
        public const int StoreMaxChainLength = 32;

        public RecordingCoordinatorOptions(
            ReplayComparisonProfile profile,
            long maxArtifactBytes = 64L * 1024 * 1024,
            int maxEventCount = 65536,
            int maxBlobBytes = 8 * 1024 * 1024,
            RecordingCapacityPolicy capacityPolicy =
                RecordingCapacityPolicy.CloseIncompleteOnSizeLimit,
            bool allowNonDurableStore = false,
            ExternalMutationPolicy externalMutationPolicy = ExternalMutationPolicy.BarrierContinue,
            int maxDeltaChainLength = 8,
            long timelineByteBudget = 0
        )
        {
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            if (maxArtifactBytes < 1 || maxEventCount < 2 || maxBlobBytes < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxArtifactBytes),
                    "Recording bounds must be positive (and allow E1+E7)."
                );
            }

            if (maxDeltaChainLength < 0 || maxDeltaChainLength > StoreMaxChainLength)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDeltaChainLength),
                    "The delta chain bound is 0 (no deltas) through StateStore.MaxChainLength."
                );
            }

            if (timelineByteBudget < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timelineByteBudget),
                    "The timeline budget is 0 (lane off) or positive."
                );
            }

            MaxArtifactBytes = maxArtifactBytes;
            MaxEventCount = maxEventCount;
            MaxBlobBytes = maxBlobBytes;
            CapacityPolicy = capacityPolicy;
            AllowNonDurableStore = allowNonDurableStore;
            ExternalMutation = externalMutationPolicy;
            MaxDeltaChainLength = maxDeltaChainLength;
            TimelineByteBudget = timelineByteBudget;
        }

        public ReplayComparisonProfile Profile { get; }

        public long MaxArtifactBytes { get; }

        public int MaxEventCount { get; }

        public int MaxBlobBytes { get; }

        public RecordingCapacityPolicy CapacityPolicy { get; }

        public ExternalMutationPolicy ExternalMutation { get; }

        public bool AllowNonDurableStore { get; }

        public int MaxDeltaChainLength { get; }

        public long TimelineByteBudget { get; }
    }
}
