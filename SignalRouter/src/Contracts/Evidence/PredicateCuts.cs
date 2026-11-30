using System;

namespace SignalRouter.Contracts
{
    public sealed class PredicateArmed : EvidenceCut
    {
        public PredicateArmed(
            EvidenceSequence sequence,
            OperationId operationId,
            PredicateContractRef predicate,
            ArgumentDigest operands,
            SemanticFingerprint fingerprint,
            ViewContractRef scope,
            string observationScope,
            Causality causality,
            ViewSequence armedSequence
        )
            : base(sequence)
        {
            ContractGrammar.ValidateIdentifier(observationScope, nameof(observationScope));
            if (operationId.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default OperationId.",
                    nameof(operationId)
                );
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default predicate reference.",
                    nameof(predicate)
                );
            }

            if (operands.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default operand digest.",
                    nameof(operands)
                );
            }

            if (fingerprint.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default fingerprint.",
                    nameof(fingerprint)
                );
            }

            if (scope.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default view scope.", nameof(scope));
            }

            OperationId = operationId;
            Predicate = predicate;
            Operands = operands;
            Fingerprint = fingerprint;
            Scope = scope;
            ObservationScope = observationScope;
            Causality = causality ?? throw new ArgumentNullException(nameof(causality));
            ArmedSequence = armedSequence;
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.PredicateArmed;

        public OperationId OperationId { get; }

        public PredicateContractRef Predicate { get; }

        public ArgumentDigest Operands { get; }

        public SemanticFingerprint Fingerprint { get; }

        public ViewContractRef Scope { get; }

        public string ObservationScope { get; }

        public Causality Causality { get; }

        public ViewSequence ArmedSequence { get; }
    }

    public sealed class PredicateResolved : EvidenceCut
    {
        public PredicateResolved(
            EvidenceSequence sequence,
            OperationId operationId,
            PredicateResolution outcome,
            ContentId witnessOrFinalObservation,
            ViewSequence resolvedSequence
        )
            : base(sequence)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default OperationId.",
                    nameof(operationId)
                );
            }

            if (witnessOrFinalObservation.IsDefault)
            {
                throw new ArgumentException(
                    "E6 resolution requires the witness or final-observation ContentId.",
                    nameof(witnessOrFinalObservation)
                );
            }

            OperationId = operationId;
            Outcome = outcome;
            WitnessOrFinalObservation = witnessOrFinalObservation;
            ResolvedSequence = resolvedSequence;
        }

        public override EvidenceCutKind Kind => EvidenceCutKind.PredicateResolved;

        public OperationId OperationId { get; }

        public PredicateResolution Outcome { get; }

        public ContentId WitnessOrFinalObservation { get; }

        public ViewSequence ResolvedSequence { get; }
    }
}
