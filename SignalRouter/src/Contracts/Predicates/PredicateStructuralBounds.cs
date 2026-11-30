using System;

namespace SignalRouter.Contracts
{
    public readonly struct PredicateStructuralBounds : IEquatable<PredicateStructuralBounds>
    {
        public PredicateStructuralBounds(
            int maxDepth,
            int maxNodeCount,
            int maxOperandLength,
            int maxBatchSize,
            int maxEvaluationSteps
        )
        {
            if (
                maxDepth < 1
                || maxNodeCount < 1
                || maxOperandLength < 1
                || maxBatchSize < 1
                || maxEvaluationSteps < 1
            )
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxDepth),
                    "Structural bounds must be positive."
                );
            }

            MaxDepth = maxDepth;
            MaxNodeCount = maxNodeCount;
            MaxOperandLength = maxOperandLength;
            MaxBatchSize = maxBatchSize;
            MaxEvaluationSteps = maxEvaluationSteps;
        }

        public static PredicateStructuralBounds Default =>
            new PredicateStructuralBounds(16, 256, 4096, 32, 65536);

        public int MaxDepth { get; }

        public int MaxNodeCount { get; }

        public int MaxOperandLength { get; }

        public int MaxBatchSize { get; }

        public int MaxEvaluationSteps { get; }

        public bool IsDefault => MaxDepth == 0;

        public bool Equals(PredicateStructuralBounds other) =>
            MaxDepth == other.MaxDepth
            && MaxNodeCount == other.MaxNodeCount
            && MaxOperandLength == other.MaxOperandLength
            && MaxBatchSize == other.MaxBatchSize
            && MaxEvaluationSteps == other.MaxEvaluationSteps;

        public override bool Equals(object? obj) =>
            obj is PredicateStructuralBounds other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(MaxDepth, MaxNodeCount);
            hash = ContractGrammar.CombineHashes(hash, MaxOperandLength);
            hash = ContractGrammar.CombineHashes(hash, MaxBatchSize);
            return ContractGrammar.CombineHashes(hash, MaxEvaluationSteps);
        }

        public static bool operator ==(
            PredicateStructuralBounds left,
            PredicateStructuralBounds right
        ) => left.Equals(right);

        public static bool operator !=(
            PredicateStructuralBounds left,
            PredicateStructuralBounds right
        ) => !left.Equals(right);
    }
}
