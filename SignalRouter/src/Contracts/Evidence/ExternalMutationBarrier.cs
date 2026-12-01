using System;

namespace SignalRouter.Contracts
{
    public sealed class ExternalMutationBarrier : EvidenceCut
    {
        public ExternalMutationBarrier(
            EvidenceSequence sequence,
            EvidenceSequence lastKnownCleanCut,
            EvidenceSequence firstObservedCut,
            SourceRevision revisionAtDetection,
            string sourceHint,
            ValueArray<RequestId> contaminatedRequests
        )
            : base(sequence)
        {
            if (firstObservedCut < lastKnownCleanCut)
            {
                throw new ArgumentException(
                    "A contamination interval cannot end before it begins.",
                    nameof(firstObservedCut)
                );
            }

            LastKnownCleanCut = lastKnownCleanCut;
            FirstObservedCut = firstObservedCut;
            RevisionAtDetection = revisionAtDetection;
            SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint));
            ContaminatedRequests = contaminatedRequests;
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.ExternalMutationBarrier;

        public EvidenceSequence LastKnownCleanCut { get; }

        public EvidenceSequence FirstObservedCut { get; }

        public SourceRevision RevisionAtDetection { get; }

        public string SourceHint { get; }

        public ValueArray<RequestId> ContaminatedRequests { get; }
    }
}
