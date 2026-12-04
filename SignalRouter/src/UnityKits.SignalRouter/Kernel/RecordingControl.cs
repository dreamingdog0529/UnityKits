using System;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public readonly struct RecordedPredicateDescriptor : IEquatable<RecordedPredicateDescriptor>
    {
        public RecordedPredicateDescriptor(string id, string version = ContractGrammar.DefaultVersion)
        {
            Id = ContractGrammar.ValidateIdentifier(id, nameof(id));
            Version = ContractGrammar.ValidateVersion(version, nameof(version));
        }

        public bool IsDefault => Id == null;

        public string Id { get; }

        public string Version { get; }

        public bool Equals(RecordedPredicateDescriptor other) => string.Equals(Id, other.Id, StringComparison.Ordinal) && string.Equals(Version, other.Version, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is RecordedPredicateDescriptor other && Equals(other);

        public override int GetHashCode() => IsDefault ? 0 : ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(Id), StringComparer.Ordinal.GetHashCode(Version));

        public override string ToString() => IsDefault ? "(default)" : $"{Id}@{Version}";

        public static bool operator ==(RecordedPredicateDescriptor left, RecordedPredicateDescriptor right) => left.Equals(right);

        public static bool operator !=(RecordedPredicateDescriptor left, RecordedPredicateDescriptor right) => !left.Equals(right);
    }

    public sealed class RecordingCatalog
    {
        public RecordingCatalog(ImmutableArray<CompletionBinding> completionBindings, ImmutableArray<StateSourceBinding> stateSourceContracts, ImmutableArray<RecordedPredicateDescriptor> recordedPredicates, int stateSourceTableVersion)
        {
            CompletionBindings = completionBindings;
            StateSourceContracts = stateSourceContracts;
            RecordedPredicates = recordedPredicates;
            StateSourceTableVersion = stateSourceTableVersion;
        }

        public ImmutableArray<CompletionBinding> CompletionBindings { get; }

        public ImmutableArray<StateSourceBinding> StateSourceContracts { get; }

        public ImmutableArray<RecordedPredicateDescriptor> RecordedPredicates { get; }

        public int StateSourceTableVersion { get; }
    }

    public sealed class OpenEvidence
    {
        public OpenEvidence(OperationId recording, string profileId, string profileVersion, string recordViewId, string recordViewVersion, string scope, string redactionPolicyId, RecordingCatalog catalog, RecordedObservation baseSnapshot, string instanceId)
        {
            Recording = recording;
            ProfileId = ContractGrammar.ValidateIdentifier(profileId, nameof(profileId));
            ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion));
            RecordViewId = ContractGrammar.ValidateIdentifier(recordViewId, nameof(recordViewId));
            RecordViewVersion = ContractGrammar.ValidateVersion(recordViewVersion, nameof(recordViewVersion));
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            RedactionPolicyId = ContractGrammar.ValidateIdentifier(redactionPolicyId, nameof(redactionPolicyId));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            BaseSnapshot = baseSnapshot ?? throw new ArgumentNullException(nameof(baseSnapshot));
            InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));
        }

        public OperationId Recording { get; }

        public string ProfileId { get; }

        public string ProfileVersion { get; }

        public string RecordViewId { get; }

        public string RecordViewVersion { get; }

        public string Scope { get; }

        public string RedactionPolicyId { get; }

        public RecordingCatalog Catalog { get; }

        public RecordedObservation BaseSnapshot { get; }

        public string InstanceId { get; }
    }

    public sealed class CloseEvidence
    {
        public CloseEvidence(OperationId recording, RecordingCloseReason reason, RecordedObservation finalSnapshot)
        {
            Recording = recording;
            Reason = reason;
            FinalSnapshot = finalSnapshot ?? throw new ArgumentNullException(nameof(finalSnapshot));
        }

        public OperationId Recording { get; }

        public RecordingCloseReason Reason { get; }

        public RecordedObservation FinalSnapshot { get; }
    }

    public enum RecordingAdmissionPolicy
    {
        RefuseUnkeyedTargets = 0,
    }

    public sealed class BarrierEvidence
    {
        public BarrierEvidence(long revisionAtDetection, string sourceHint, ImmutableArray<OperationId> contaminatedOperations)
        {
            if (revisionAtDetection < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(revisionAtDetection), "Revision must be non-negative.");
            }

            RevisionAtDetection = revisionAtDetection;
            SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint));
            ContaminatedOperations = contaminatedOperations;
        }

        public long RevisionAtDetection { get; }

        public string SourceHint { get; }

        public ImmutableArray<OperationId> ContaminatedOperations { get; }
    }

    public readonly struct BarrierAnswer
    {
        private BarrierAnswer(EvidenceReadiness readiness, OutcomeReason? requestedClose)
        {
            Readiness = readiness;
            RequestedClose = requestedClose;
        }

        public EvidenceReadiness Readiness { get; }

        public OutcomeReason? RequestedClose { get; }

        public static BarrierAnswer Continue(EvidenceReadiness readiness) => new BarrierAnswer(readiness, null);

        public static BarrierAnswer RequestClose(EvidenceReadiness readiness, OutcomeReason reason)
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
        public WaitPollEvidence(OperationId operation, RecordedPredicateDescriptor predicate, long revision)
        {
            if (operation.IsDefault)
            {
                throw new ArgumentException("A wait poll requires a non-default operation.", nameof(operation));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("A wait poll requires a non-default predicate descriptor.", nameof(predicate));
            }

            Operation = operation;
            Predicate = predicate;
            Revision = revision;
        }

        public OperationId Operation { get; }

        public RecordedPredicateDescriptor Predicate { get; }

        public long Revision { get; }
    }

    public sealed class WaitArmedEvidence
    {
        public WaitArmedEvidence(OperationId operation, RecordedPredicateDescriptor predicate, Digest operandsDigest, Digest semanticDigest, string recordViewId, string recordViewVersion, string observationScope, Causality causality, long armedViewSequence)
        {
            Operation = operation;
            Predicate = predicate;
            OperandsDigest = operandsDigest;
            SemanticDigest = semanticDigest;
            RecordViewId = ContractGrammar.ValidateIdentifier(recordViewId, nameof(recordViewId));
            RecordViewVersion = ContractGrammar.ValidateVersion(recordViewVersion, nameof(recordViewVersion));
            ObservationScope = ContractGrammar.ValidateIdentifier(observationScope, nameof(observationScope));
            Causality = causality ?? throw new ArgumentNullException(nameof(causality));
            ArmedViewSequence = armedViewSequence;
        }

        public OperationId Operation { get; }

        public RecordedPredicateDescriptor Predicate { get; }

        public Digest OperandsDigest { get; }

        public Digest SemanticDigest { get; }

        public string RecordViewId { get; }

        public string RecordViewVersion { get; }

        public string ObservationScope { get; }

        public Causality Causality { get; }

        public long ArmedViewSequence { get; }
    }

    public sealed class WaitResolvedEvidence
    {
        public WaitResolvedEvidence(OperationId operation, PredicateResolution outcome, RecordedObservation witnessOrFinal, long resolvedViewSequence)
        {
            Operation = operation;
            Outcome = outcome;
            WitnessOrFinal = witnessOrFinal ?? throw new ArgumentNullException(nameof(witnessOrFinal));
            ResolvedViewSequence = resolvedViewSequence;
        }

        public OperationId Operation { get; }

        public PredicateResolution Outcome { get; }

        public RecordedObservation WitnessOrFinal { get; }

        public long ResolvedViewSequence { get; }
    }

    public sealed class AssertionEvidence
    {
        public AssertionEvidence(string instanceId, long watermark, string viewId, string viewVersion, int stateSourceTableVersion, string scope, string domain, RecordedObservation snapshot, bool completeForScope, RecordedPredicateDescriptor predicate, Digest operandsDigest, ImmutableArray<ClauseEvaluation> clauses, PredicateEvaluationOutcome outcome, ImmutableArray<string> witnessPaths)
        {
            InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId));
            Watermark = watermark;
            ViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId));
            ViewVersion = ContractGrammar.ValidateVersion(viewVersion, nameof(viewVersion));
            StateSourceTableVersion = stateSourceTableVersion;
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            Domain = ContractGrammar.ValidateIdentifier(domain, nameof(domain));
            Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
            CompleteForScope = completeForScope;
            Predicate = predicate;
            OperandsDigest = operandsDigest;
            Clauses = clauses;
            Outcome = outcome;
            WitnessPaths = witnessPaths;
        }

        public string InstanceId { get; }

        public long Watermark { get; }

        public string ViewId { get; }

        public string ViewVersion { get; }

        public int StateSourceTableVersion { get; }

        public string Scope { get; }

        public string Domain { get; }

        public RecordedObservation Snapshot { get; }

        public bool CompleteForScope { get; }

        public RecordedPredicateDescriptor Predicate { get; }

        public Digest OperandsDigest { get; }

        public ImmutableArray<ClauseEvaluation> Clauses { get; }

        public PredicateEvaluationOutcome Outcome { get; }

        public ImmutableArray<string> WitnessPaths { get; }
    }

    public sealed class PredicateAssertion
    {
        public PredicateAssertion(RecordedPredicateDescriptor predicate, PredicateDefinition definition)
        {
            if (predicate.IsDefault)
            {
                throw new ArgumentException("Assertion requires a non-default predicate descriptor.", nameof(predicate));
            }

            Predicate = predicate;
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public RecordedPredicateDescriptor Predicate { get; }

        public PredicateDefinition Definition { get; }
    }

    public sealed class AssertionBatch
    {
        public AssertionBatch(ImmutableArray<PredicateAssertion> predicates, Principal principal, IAssertionObserver observer, bool diagnosticOnly = false)
        {
            if (predicates.IsDefault || predicates.Length == 0)
            {
                throw new ArgumentException("An assertion batch contains at least one predicate.", nameof(predicates));
            }

            Predicates = predicates;
            Principal = principal ?? throw new ArgumentNullException(nameof(principal));
            Observer = observer ?? throw new ArgumentNullException(nameof(observer));
            DiagnosticOnly = diagnosticOnly;
        }

        public ImmutableArray<PredicateAssertion> Predicates { get; }

        public Principal Principal { get; }

        public IAssertionObserver Observer { get; }

        public bool DiagnosticOnly { get; }
    }

    public interface IAssertionObserver
    {
        void OnEvaluated(ImmutableArray<PredicateEvaluationResult> results);
    }

    public interface IWaitObserver
    {
        void OnResolved(OperationId operation, PredicateResolution resolution);
    }

    public interface IRecordingObserver
    {
        void OnOpened(OperationId recording);

        void OnOpenRefused(OperationId recording, string reasonCode);

        void OnClosed(OperationId recording, RecordingCloseReason reason);

        void OnFailed(OperationId recording, string reasonCode);
    }

    public sealed class RecordingOpenRequest
    {
        public const string DefaultProfileId = "default";
        public const string DefaultRecordViewId = "record-default";

        public RecordingOpenRequest(string profileId, string recordViewId, string scope = ViewContractDescriptor.RootScope, string redactionPolicyId = RedactionOptions.DefaultPolicyId, ImmutableArray<RecordedPredicateDescriptor> recordedPredicates = default, string profileVersion = ContractGrammar.DefaultVersion, string recordViewVersion = ContractGrammar.DefaultVersion)
        {
            ProfileId = ContractGrammar.ValidateIdentifier(profileId, nameof(profileId));
            ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion));
            RecordViewId = ContractGrammar.ValidateIdentifier(recordViewId, nameof(recordViewId));
            RecordViewVersion = ContractGrammar.ValidateVersion(recordViewVersion, nameof(recordViewVersion));
            Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            RedactionPolicyId = ContractGrammar.ValidateIdentifier(redactionPolicyId, nameof(redactionPolicyId));
            RecordedPredicates = recordedPredicates.IsDefault ? ImmutableArray<RecordedPredicateDescriptor>.Empty : recordedPredicates;
        }

        public string ProfileId { get; }

        public string ProfileVersion { get; }

        public string RecordViewId { get; }

        public string RecordViewVersion { get; }

        public string Scope { get; }

        public string RedactionPolicyId { get; }

        public ImmutableArray<RecordedPredicateDescriptor> RecordedPredicates { get; }
    }
}
