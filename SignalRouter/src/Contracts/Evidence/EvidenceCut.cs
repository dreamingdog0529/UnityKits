namespace SignalRouter.Contracts
{
    public enum EvidenceCutKind
    {
        RecordingOpened,

        AdmissionCut,

        EffectPermit,

        TerminalCut,

        ExternalMutationBarrier,

        PredicateArmed,

        PredicateResolved,

        RecordingClosed,

        AssertionEvaluated,
    }

    public abstract class EvidenceCut
    {
        private protected EvidenceCut(EvidenceSequence sequence)
        {
            Sequence = sequence;
        }

        public abstract EvidenceCutKind Kind { get; }

        public EvidenceSequence Sequence { get; }
    }
}
