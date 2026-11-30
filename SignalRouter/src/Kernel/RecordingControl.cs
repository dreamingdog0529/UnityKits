using System;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public sealed class RecordingCatalog
    {
        public RecordingCatalog(
            ValueArray<CompletionBinding> completionBindings,
            ValueArray<StateSourceBinding> stateSourceContracts,
            ValueArray<PredicateContractRef> predicateContracts,
            int stateSourceTableVersion
        )
        {
            CompletionBindings = completionBindings;
            StateSourceContracts = stateSourceContracts;
            PredicateContracts = predicateContracts;
            StateSourceTableVersion = stateSourceTableVersion;
        }

        public ValueArray<CompletionBinding> CompletionBindings { get; }

        public ValueArray<StateSourceBinding> StateSourceContracts { get; }

        public ValueArray<PredicateContractRef> PredicateContracts { get; }

        public int StateSourceTableVersion { get; }
    }

    public sealed class OpenEvidence
    {
        public OpenEvidence(
            OperationId recording,
            ReplayComparisonProfileRef profile,
            ViewContractRef recordView,
            string scope,
            RedactionPolicyId redactionPolicy,
            RecordingCatalog catalog,
            RecordMaterialization baseSnapshot,
            RuntimeIncarnationId incarnation
        )
        {
            Recording = recording;
            Profile = profile;
            RecordView = recordView;
            Scope = scope;
            RedactionPolicy = redactionPolicy;
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            BaseSnapshot = baseSnapshot ?? throw new ArgumentNullException(nameof(baseSnapshot));
            Incarnation = incarnation;
        }

        public OperationId Recording { get; }

        public ReplayComparisonProfileRef Profile { get; }

        public ViewContractRef RecordView { get; }

        public string Scope { get; }

        public RedactionPolicyId RedactionPolicy { get; }

        public RecordingCatalog Catalog { get; }

        public RecordMaterialization BaseSnapshot { get; }

        public RuntimeIncarnationId Incarnation { get; }
    }

    public sealed class CloseEvidence
    {
        public CloseEvidence(
            OperationId recording,
            RecordingCloseReason reason,
            RecordMaterialization finalSnapshot
        )
        {
            Recording = recording;
            Reason = reason;
            FinalSnapshot = finalSnapshot ?? throw new ArgumentNullException(nameof(finalSnapshot));
        }

        public OperationId Recording { get; }

        public RecordingCloseReason Reason { get; }

        public RecordMaterialization FinalSnapshot { get; }
    }

    public enum RecordingAdmissionPolicy
    {
        RefuseUnkeyedTargets = 0,
    }

    public sealed class BarrierEvidence
    {
        public BarrierEvidence(
            SourceRevision revisionAtDetection,
            string sourceHint,
            ValueArray<RequestId> contaminatedRequests
        )
        {
            RevisionAtDetection = revisionAtDetection;
            SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint));
            ContaminatedRequests = contaminatedRequests;
        }

        public SourceRevision RevisionAtDetection { get; }

        public string SourceHint { get; }

        public ValueArray<RequestId> ContaminatedRequests { get; }
    }

    public readonly struct BarrierAnswer
    {
        private BarrierAnswer(EvidenceReadiness readiness, IncompleteReason? requestedClose)
        {
            Readiness = readiness;
            RequestedClose = requestedClose;
        }

        public EvidenceReadiness Readiness { get; }

        public IncompleteReason? RequestedClose { get; }

        public static BarrierAnswer Continue(EvidenceReadiness readiness) =>
            new BarrierAnswer(readiness, null);

        public static BarrierAnswer RequestClose(
            EvidenceReadiness readiness,
            IncompleteReason reason
        )
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("A close request requires a reason.", nameof(reason));
            }

            return new BarrierAnswer(readiness, reason);
        }
    }

    public sealed class WaitPollEvidence
    {
        public WaitPollEvidence(
            OperationId operation,
            PredicateContractRef predicate,
            SourceRevision revision
        )
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException(
                    "A wait poll requires a non-default operation.",
                    nameof(operation)
                );
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException(
                    "A wait poll requires a non-default predicate reference.",
                    nameof(predicate)
                );
            }

            Operation = operation;
            Predicate = predicate;
            Revision = revision;
        }

        public OperationId Operation { get; }

        public PredicateContractRef Predicate { get; }

        public SourceRevision Revision { get; }
    }

    public sealed class WaitArmedEvidence
    {
        public WaitArmedEvidence(
            OperationId operation,
            PredicateContractRef predicate,
            ArgumentDigest operands,
            SemanticFingerprint fingerprint,
            Causality causality,
            ViewSequence armedSequence
        )
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default operation.",
                    nameof(operation)
                );
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default predicate reference.",
                    nameof(predicate)
                );
            }

            Operation = operation;
            Predicate = predicate;
            Operands = operands;
            Fingerprint = fingerprint;
            Causality = causality ?? throw new ArgumentNullException(nameof(causality));
            ArmedSequence = armedSequence;
        }

        public OperationId Operation { get; }

        public PredicateContractRef Predicate { get; }

        public ArgumentDigest Operands { get; }

        public SemanticFingerprint Fingerprint { get; }

        public Causality Causality { get; }

        public ViewSequence ArmedSequence { get; }
    }

    public sealed class WaitResolvedEvidence
    {
        public WaitResolvedEvidence(
            OperationId operation,
            PredicateResolution resolution,
            RecordMaterialization observation,
            ViewSequence resolvedSequence
        )
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException(
                    "E6 requires a non-default operation.",
                    nameof(operation)
                );
            }

            Operation = operation;
            Resolution = resolution;
            Observation = observation ?? throw new ArgumentNullException(nameof(observation));
            ResolvedSequence = resolvedSequence;
        }

        public OperationId Operation { get; }

        public PredicateResolution Resolution { get; }

        public RecordMaterialization Observation { get; }

        public ViewSequence ResolvedSequence { get; }
    }

    public sealed class AssertionEvidence
    {
        public AssertionEvidence(
            PredicateContractRef predicate,
            ArgumentDigest operands,
            SecurityDomainId domain,
            int stateSourceTableVersion,
            RecordMaterialization snapshot,
            ValueArray<ClauseEvaluation> clauses,
            PredicateEvaluationOutcome outcome
        )
        {
            if (predicate.IsDefault)
            {
                throw new ArgumentException(
                    "E8 requires a non-default predicate reference.",
                    nameof(predicate)
                );
            }

            if (domain.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default domain.", nameof(domain));
            }

            Predicate = predicate;
            Operands = operands;
            Domain = domain;
            StateSourceTableVersion = stateSourceTableVersion;
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            Clauses = clauses;
            Outcome = outcome;
        }

        public PredicateContractRef Predicate { get; }

        public ArgumentDigest Operands { get; }

        public SecurityDomainId Domain { get; }

        public int StateSourceTableVersion { get; }

        public RecordMaterialization Snapshot { get; }

        public ValueArray<ClauseEvaluation> Clauses { get; }

        public PredicateEvaluationOutcome Outcome { get; }
    }

    public interface IRecordingCoordinator : IEvidenceCoordinator
    {
        void Bind(IRecordObservationServices services);

        EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence);

        EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence);

        BarrierAnswer CommitExternalMutation(BarrierEvidence evidence);

        EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence);

        EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence);

        EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence);

        void NotifyTeardown();

        IncompleteReason? CloseRequested { get; }

        RecordingAdmissionPolicy AdmissionPolicy { get; }

        void OfferWaitPoll(WaitPollEvidence evidence);
    }

    public interface IRecordingObserver
    {
        void OnOpened(OperationId recording);

        void OnOpenRefused(OperationId recording, string reasonCode);

        void OnClosed(OperationId recording, RecordingCloseReason reason);

        void OnFailed(OperationId recording, string reasonCode);
    }

    public interface IRecordingControl
    {
        OperationId OpenRecording(RecordingOpenRequest request, IRecordingObserver observer);

        void CloseRecording(OperationId recording, IRecordingObserver observer);
    }

    public sealed class RecordingOpenRequest
    {
        public RecordingOpenRequest(
            ReplayComparisonProfileRef profile,
            ViewContractRef recordView,
            string scope,
            RedactionPolicyId redactionPolicy
        )
        {
            if (profile.IsDefault)
            {
                throw new ArgumentException(
                    "An open requires a non-default profile reference.",
                    nameof(profile)
                );
            }

            if (recordView.IsDefault)
            {
                throw new ArgumentException(
                    "An open requires a non-default record view.",
                    nameof(recordView)
                );
            }

            if (redactionPolicy.IsDefault)
            {
                throw new ArgumentException(
                    "An open requires a non-default redaction policy.",
                    nameof(redactionPolicy)
                );
            }

            Profile = profile;
            RecordView = recordView;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            RedactionPolicy = redactionPolicy;
        }

        public ReplayComparisonProfileRef Profile { get; }

        public ViewContractRef RecordView { get; }

        public string Scope { get; }

        public RedactionPolicyId RedactionPolicy { get; }
    }
}
