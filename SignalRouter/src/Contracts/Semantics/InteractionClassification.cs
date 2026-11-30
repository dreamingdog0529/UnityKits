using System;

namespace SignalRouter.Contracts
{
    public enum InteractionShape
    {
        TerminalWithoutEffect,

        TerminalWithEffect,

        AdmittedOnly,

        PermittedWithoutTerminal,
    }

    public sealed class InteractionClassification : IEquatable<InteractionClassification>
    {
        public InteractionClassification(
            RequestId requestId,
            InteractionShape shape,
            InteractionOutcome readerOutcome,
            bool evidenceIncomplete,
            bool contaminated,
            bool strictReplayStopsBeforeEffect
        )
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException(
                    "Classification requires a non-default RequestId.",
                    nameof(requestId)
                );
            }

            RequestId = requestId;
            Shape = shape;
            ReaderOutcome = readerOutcome;
            EvidenceIncomplete = evidenceIncomplete;
            Contaminated = contaminated;
            StrictReplayStopsBeforeEffect = strictReplayStopsBeforeEffect;
        }

        public RequestId RequestId { get; }

        public InteractionShape Shape { get; }

        public InteractionOutcome ReaderOutcome { get; }

        public bool EvidenceIncomplete { get; }

        public bool Contaminated { get; }

        public bool StrictReplayStopsBeforeEffect { get; }

        public bool Equals(InteractionClassification? other) =>
            other != null
            && RequestId.Equals(other.RequestId)
            && Shape == other.Shape
            && ReaderOutcome == other.ReaderOutcome
            && EvidenceIncomplete == other.EvidenceIncomplete
            && Contaminated == other.Contaminated
            && StrictReplayStopsBeforeEffect == other.StrictReplayStopsBeforeEffect;

        public override bool Equals(object? obj) => Equals(obj as InteractionClassification);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(RequestId.GetHashCode(), (int)Shape);
            hash = ContractGrammar.CombineHashes(hash, (int)ReaderOutcome);
            hash = ContractGrammar.CombineHashes(hash, EvidenceIncomplete ? 1 : 0);
            hash = ContractGrammar.CombineHashes(hash, Contaminated ? 1 : 0);
            return ContractGrammar.CombineHashes(hash, StrictReplayStopsBeforeEffect ? 1 : 0);
        }

        public override string ToString() => $"{RequestId}: {Shape} -> {ReaderOutcome}";
    }
}
