using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Contracts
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

    public readonly struct RecordingCloseReason : IEquatable<RecordingCloseReason>
    {
        private readonly OutcomeReason _reason;

        private RecordingCloseReason(bool completed, OutcomeReason reason)
        {
            IsCompleted = completed;
            this._reason = reason;
        }

        public static RecordingCloseReason Completed => new RecordingCloseReason(true, default);

        public static RecordingCloseReason Incomplete(OutcomeReason reason)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("An Incomplete close requires a reason.", nameof(reason));
            }

            return new RecordingCloseReason(false, reason);
        }

        public bool IsDefault => !IsCompleted && _reason.IsDefault;

        public bool IsCompleted { get; }

        public OutcomeReason Reason => !IsCompleted && !_reason.IsDefault ? _reason : throw new InvalidOperationException("Only an Incomplete close carries a reason.");

        public bool Equals(RecordingCloseReason other) => IsCompleted == other.IsCompleted && _reason.Equals(other._reason);

        public override bool Equals(object? obj) => obj is RecordingCloseReason other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(IsCompleted ? 1 : 0, _reason.GetHashCode());

        public override string ToString() => IsCompleted ? "Completed" : $"Incomplete({_reason})";

        public static bool operator ==(RecordingCloseReason left, RecordingCloseReason right) => left.Equals(right);

        public static bool operator !=(RecordingCloseReason left, RecordingCloseReason right) => !left.Equals(right);
    }

    public readonly struct ClauseEvaluation : IEquatable<ClauseEvaluation>
    {
        public ClauseEvaluation(string clauseId, string expected, string actual)
        {
            ClauseId = ContractGrammar.ValidateIdentifier(clauseId, nameof(clauseId));
            Expected = ContractGrammar.ValidateIdentifier(expected, nameof(expected));
            Actual = ContractGrammar.ValidateIdentifier(actual, nameof(actual));
        }

        public string ClauseId { get; }

        public string Expected { get; }

        public string Actual { get; }

        public bool Equals(ClauseEvaluation other) => string.Equals(ClauseId, other.ClauseId, StringComparison.Ordinal) && string.Equals(Expected, other.Expected, StringComparison.Ordinal) && string.Equals(Actual, other.Actual, StringComparison.Ordinal);

        public override bool Equals(object? obj) => obj is ClauseEvaluation other && Equals(other);

        public override int GetHashCode()
        {
            var hash = ContractGrammar.CombineHashes(StringComparer.Ordinal.GetHashCode(ClauseId), StringComparer.Ordinal.GetHashCode(Expected));
            return ContractGrammar.CombineHashes(hash, StringComparer.Ordinal.GetHashCode(Actual));
        }

        public override string ToString() => $"{ClauseId}: expected {Expected}, actual {Actual}";

        public static bool operator ==(ClauseEvaluation left, ClauseEvaluation right) => left.Equals(right);

        public static bool operator !=(ClauseEvaluation left, ClauseEvaluation right) => !left.Equals(right);
    }

    public sealed class EvidenceCut
    {
        private EvidenceCut(EvidenceCutKind kind, EvidenceSequence sequence)
        {
            Kind = kind;
            Sequence = sequence;
        }

        public EvidenceCutKind Kind { get; }

        public EvidenceSequence Sequence { get; }

        // RecordingOpened
        public ReplayComparisonProfileRef Profile { get; private set; }

        public ViewContractRef RecordView { get; private set; }

        public RedactionPolicyId RedactionPolicy { get; private set; }

        public ImmutableArray<CompletionBinding> CompletionBindings { get; private set; }

        public ImmutableArray<StateSourceBinding> StateSourceContracts { get; private set; }

        public ImmutableArray<PredicateContractRef> PredicateContracts { get; private set; }

        public ContentId BaseSnapshot { get; private set; }

        // Shared by RecordingOpened and AssertionEvaluated
        public RuntimeIncarnationId Incarnation { get; private set; }

        // Shared by AdmissionCut, EffectPermit and TerminalCut
        public RequestId RequestId { get; private set; }

        public LogicalOrder LogicalOrder { get; private set; }

        // Shared by AdmissionCut and PredicateArmed
        public SemanticFingerprint Fingerprint { get; private set; }

        // AdmissionCut
        public CapabilityInvocation Invocation { get; private set; } = null!;

        public RecordedArguments Arguments { get; private set; } = null!;

        public ResolvedTarget ResolvedTarget { get; private set; }

        public IdentityEnvelope Envelope { get; private set; } = null!;

        // Shared by EffectPermit and AssertionEvaluated
        public SourceRevision Watermark { get; private set; }

        // EffectPermit
        public ContentId BeforeView { get; private set; }

        public bool ReusedCheckpointBlob { get; private set; }

        // TerminalCut
        public InteractionOutcome Outcome { get; private set; }

        public bool EffectPermitted { get; private set; }

        public ContentId AfterView { get; private set; }

        public OutcomeReason? RejectionReason { get; private set; }

        public OutcomeReason? FaultCode { get; private set; }

        public CompletionEvidence? CompletionEvidence { get; private set; }

        public PostconditionResult? Postcondition { get; private set; }

        public CancellationEvidence? Cancellation { get; private set; }

        public ImmutableArray<ContinuationCommitment> Continuations { get; private set; }

        // ExternalMutationBarrier
        public EvidenceSequence LastKnownCleanCut { get; private set; }

        public EvidenceSequence FirstObservedCut { get; private set; }

        public SourceRevision RevisionAtDetection { get; private set; }

        public string SourceHint { get; private set; } = string.Empty;

        public ImmutableArray<RequestId> ContaminatedRequests { get; private set; }

        // Shared by PredicateArmed and PredicateResolved
        public OperationId OperationId { get; private set; }

        // Shared by PredicateArmed and AssertionEvaluated
        public PredicateContractRef Predicate { get; private set; }

        public ArgumentDigest Operands { get; private set; }

        // PredicateArmed
        public ViewContractRef ViewScope { get; private set; }

        public string ObservationScope { get; private set; } = string.Empty;

        public Causality Causality { get; private set; } = null!;

        public ViewSequence ArmedSequence { get; private set; }

        // PredicateResolved
        public PredicateResolution Resolution { get; private set; }

        public ContentId WitnessOrFinalObservation { get; private set; }

        public ViewSequence ResolvedSequence { get; private set; }

        // RecordingClosed
        public RecordingCloseReason Reason { get; private set; }

        public long DeclaredEventCount { get; private set; }

        public ContentId FinalCheckpoint { get; private set; }

        public ImmutableArray<ContentId> DeclaredReachableContentIds { get; private set; }

        // AssertionEvaluated
        public ViewContractRef View { get; private set; }

        public int StateSourceTableVersion { get; private set; }

        public string Scope { get; private set; } = string.Empty;

        public SecurityDomainId Domain { get; private set; }

        public ContentId Snapshot { get; private set; }

        public bool CompleteForScope { get; private set; }

        public ImmutableArray<ClauseEvaluation> Clauses { get; private set; }

        public PredicateEvaluationOutcome PredicateOutcome { get; private set; }

        public ImmutableArray<string> WitnessPaths { get; private set; }

        public static EvidenceCut RecordingOpened(EvidenceSequence sequence, ReplayComparisonProfileRef profile, ViewContractRef recordView, RedactionPolicyId redactionPolicy, ImmutableArray<CompletionBinding> completionBindings, ImmutableArray<StateSourceBinding> stateSourceContracts, ImmutableArray<PredicateContractRef> predicateContracts, RuntimeIncarnationId incarnation, ContentId baseSnapshot)
        {
            if (profile.IsDefault)
            {
                throw new ArgumentException("E1 requires a non-default comparison profile.", nameof(profile));
            }

            if (recordView.IsDefault)
            {
                throw new ArgumentException("E1 requires a non-default record view contract.", nameof(recordView));
            }

            if (redactionPolicy.IsDefault)
            {
                throw new ArgumentException("E1 requires a non-default redaction policy id.", nameof(redactionPolicy));
            }

            if (incarnation.IsDefault)
            {
                throw new ArgumentException("E1 requires a non-default incarnation id.", nameof(incarnation));
            }

            if (baseSnapshot.IsDefault)
            {
                throw new ArgumentException("E1 requires a non-default base snapshot ContentId.", nameof(baseSnapshot));
            }

            return new EvidenceCut(EvidenceCutKind.RecordingOpened, sequence)
            {
                Profile = profile,
                RecordView = recordView,
                RedactionPolicy = redactionPolicy,
                CompletionBindings = completionBindings,
                StateSourceContracts = stateSourceContracts,
                PredicateContracts = predicateContracts,
                Incarnation = incarnation,
                BaseSnapshot = baseSnapshot,
            };
        }

        public static EvidenceCut AdmissionCut(EvidenceSequence sequence, RequestId requestId, LogicalOrder logicalOrder, SemanticFingerprint fingerprint, CapabilityInvocation invocation, RecordedArguments arguments, ResolvedTarget resolvedTarget, IdentityEnvelope envelope)
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException("E2 requires a non-default RequestId.", nameof(requestId));
            }

            if (fingerprint.IsDefault)
            {
                throw new ArgumentException("E2 requires a non-default fingerprint.", nameof(fingerprint));
            }

            if (resolvedTarget.IsDefault)
            {
                throw new ArgumentException("E2 requires a non-default resolved target.", nameof(resolvedTarget));
            }

            if (invocation == null)
            {
                throw new ArgumentNullException(nameof(invocation));
            }

            if (arguments == null)
            {
                throw new ArgumentNullException(nameof(arguments));
            }

            if (!InvocationCanonicalizer.DigestOf(arguments).Equals(invocation.Arguments))
            {
                throw new ArgumentException("The recorded arguments do not re-digest to the invocation's argument digest.", nameof(arguments));
            }

            return new EvidenceCut(EvidenceCutKind.AdmissionCut, sequence)
            {
                RequestId = requestId,
                LogicalOrder = logicalOrder,
                Fingerprint = fingerprint,
                Invocation = invocation,
                Arguments = arguments,
                ResolvedTarget = resolvedTarget,
                Envelope = envelope ?? throw new ArgumentNullException(nameof(envelope)),
            };
        }

        public static EvidenceCut EffectPermit(EvidenceSequence sequence, RequestId requestId, LogicalOrder logicalOrder, SourceRevision watermark, ContentId beforeView, bool reusedCheckpointBlob)
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException("E3 requires a non-default RequestId.", nameof(requestId));
            }

            if (beforeView.IsDefault)
            {
                throw new ArgumentException("E3 requires a non-default before-view ContentId.", nameof(beforeView));
            }

            return new EvidenceCut(EvidenceCutKind.EffectPermit, sequence)
            {
                RequestId = requestId,
                LogicalOrder = logicalOrder,
                Watermark = watermark,
                BeforeView = beforeView,
                ReusedCheckpointBlob = reusedCheckpointBlob,
            };
        }

        public static EvidenceCut TerminalCut(EvidenceSequence sequence, RequestId requestId, LogicalOrder logicalOrder, InteractionOutcome outcome, bool effectPermitted, ContentId afterView, OutcomeReason? rejectionReason = null, OutcomeReason? faultCode = null, CompletionEvidence? completionEvidence = null, PostconditionResult? postcondition = null, CancellationEvidence? cancellation = null, ImmutableArray<ContinuationCommitment>? continuations = null)
        {
            if (requestId.IsDefault)
            {
                throw new ArgumentException("E4 requires a non-default RequestId.", nameof(requestId));
            }

            if (outcome == InteractionOutcome.OutcomeUnknown)
            {
                throw new ArgumentException("An E4 never records OutcomeUnknown; that terminal is the reader's answer for a missing E4.", nameof(outcome));
            }

            if (afterView.IsDefault)
            {
                throw new ArgumentException("E4 requires a non-default after-view ContentId (guarantees.md §5.4).", nameof(afterView));
            }

            if (outcome == InteractionOutcome.Rejected)
            {
                if (effectPermitted)
                {
                    throw new ArgumentException("Rejected MUST imply effectPermitted = false (guarantees.md §3.1).", nameof(effectPermitted));
                }

                if (rejectionReason == null || rejectionReason.Value.IsDefault)
                {
                    throw new ArgumentException("A Rejected terminal requires a rejection reason.", nameof(rejectionReason));
                }
            }
            else if (rejectionReason != null)
            {
                throw new ArgumentException("Only a Rejected terminal carries a rejection reason.", nameof(rejectionReason));
            }

            if (outcome == InteractionOutcome.Faulted)
            {
                if (faultCode == null || faultCode.Value.IsDefault)
                {
                    throw new ArgumentException("A Faulted terminal requires a stable fault code.", nameof(faultCode));
                }

                if (!effectPermitted && faultCode.Value != OutcomeReason.EvidenceUnavailable)
                {
                    throw new ArgumentException("Only the pre-effect evidence failure (EvidenceUnavailable) may fault without a permitted effect (guarantees.md §3.1).", nameof(faultCode));
                }

                if (effectPermitted && faultCode.Value == OutcomeReason.EvidenceUnavailable)
                {
                    throw new ArgumentException("EvidenceUnavailable names the pre-effect evidence failure; it implies no permitted effect.", nameof(faultCode));
                }
            }
            else if (faultCode != null)
            {
                throw new ArgumentException("Only a Faulted terminal carries a fault code.", nameof(faultCode));
            }

            if (outcome == InteractionOutcome.Succeeded)
            {
                if (!effectPermitted)
                {
                    throw new ArgumentException("A Succeeded terminal implies a permitted effect.", nameof(effectPermitted));
                }

                if (completionEvidence == null)
                {
                    throw new ArgumentException("A Succeeded terminal requires completion evidence (guarantees.md §5.4).", nameof(completionEvidence));
                }
            }
            else if (completionEvidence != null)
            {
                throw new ArgumentException("Completion evidence is required exactly for Succeeded (guarantees.md §5.4).", nameof(completionEvidence));
            }

            if (outcome == InteractionOutcome.Cancelled)
            {
                if (cancellation == null)
                {
                    throw new ArgumentException("A Cancelled terminal requires cancellation evidence (guarantees.md §5.7).", nameof(cancellation));
                }
            }

            if (cancellation != null && cancellation.EffectPermitted != effectPermitted)
            {
                throw new ArgumentException("Cancellation evidence must agree with the terminal's permit flag.", nameof(cancellation));
            }

            var postconditionFailed = postcondition == PostconditionResult.False || postcondition == PostconditionResult.TimedOut || postcondition == PostconditionResult.Unknown;
            var isPostconditionFault = faultCode != null && faultCode.Value == OutcomeReason.CompletionPostconditionNotSatisfied;
            if (isPostconditionFault && !postconditionFailed)
            {
                throw new ArgumentException("Faulted(CompletionPostconditionNotSatisfied) requires the failing postcondition detail (False | TimedOut | Unknown).", nameof(postcondition));
            }

            if (postconditionFailed && !isPostconditionFault)
            {
                throw new ArgumentException("A failing postcondition detail terminates the interaction Faulted(CompletionPostconditionNotSatisfied); it cannot attach to another terminal.", nameof(postcondition));
            }

            if (continuations != null)
            {
                var ordinals = new HashSet<int>();
                foreach (var commitment in continuations.Value)
                {
                    if (!ordinals.Add(commitment.Ordinal))
                    {
                        throw new ArgumentException("Continuation ordinals must be unique within one terminal; replay binds by (ParentRequestId, ContinuationOrdinal).", nameof(continuations));
                    }
                }
            }

            return new EvidenceCut(EvidenceCutKind.TerminalCut, sequence)
            {
                RequestId = requestId,
                LogicalOrder = logicalOrder,
                Outcome = outcome,
                EffectPermitted = effectPermitted,
                AfterView = afterView,
                RejectionReason = rejectionReason,
                FaultCode = faultCode,
                CompletionEvidence = completionEvidence,
                Postcondition = postcondition,
                Cancellation = cancellation,
                Continuations = continuations ?? ImmutableArray<ContinuationCommitment>.Empty,
            };
        }

        public static EvidenceCut ExternalMutationBarrier(EvidenceSequence sequence, EvidenceSequence lastKnownCleanCut, EvidenceSequence firstObservedCut, SourceRevision revisionAtDetection, string sourceHint, ImmutableArray<RequestId> contaminatedRequests)
        {
            if (firstObservedCut < lastKnownCleanCut)
            {
                throw new ArgumentException("A contamination interval cannot end before it begins.", nameof(firstObservedCut));
            }

            return new EvidenceCut(EvidenceCutKind.ExternalMutationBarrier, sequence)
            {
                LastKnownCleanCut = lastKnownCleanCut,
                FirstObservedCut = firstObservedCut,
                RevisionAtDetection = revisionAtDetection,
                SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint)),
                ContaminatedRequests = contaminatedRequests,
            };
        }

        public static EvidenceCut PredicateArmed(EvidenceSequence sequence, OperationId operationId, PredicateContractRef predicate, ArgumentDigest operands, SemanticFingerprint fingerprint, ViewContractRef scope, string observationScope, Causality causality, ViewSequence armedSequence)
        {
            ContractGrammar.ValidateIdentifier(observationScope, nameof(observationScope));
            if (operationId.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default OperationId.", nameof(operationId));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default predicate reference.", nameof(predicate));
            }

            if (operands.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default operand digest.", nameof(operands));
            }

            if (fingerprint.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default fingerprint.", nameof(fingerprint));
            }

            if (scope.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default view scope.", nameof(scope));
            }

            return new EvidenceCut(EvidenceCutKind.PredicateArmed, sequence)
            {
                OperationId = operationId,
                Predicate = predicate,
                Operands = operands,
                Fingerprint = fingerprint,
                ViewScope = scope,
                ObservationScope = observationScope,
                Causality = causality ?? throw new ArgumentNullException(nameof(causality)),
                ArmedSequence = armedSequence,
            };
        }

        public static EvidenceCut PredicateResolved(EvidenceSequence sequence, OperationId operationId, PredicateResolution outcome, ContentId witnessOrFinalObservation, ViewSequence resolvedSequence)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("E6 requires a non-default OperationId.", nameof(operationId));
            }

            if (witnessOrFinalObservation.IsDefault)
            {
                throw new ArgumentException("E6 resolution requires the witness or final-observation ContentId.", nameof(witnessOrFinalObservation));
            }

            return new EvidenceCut(EvidenceCutKind.PredicateResolved, sequence)
            {
                OperationId = operationId,
                Resolution = outcome,
                WitnessOrFinalObservation = witnessOrFinalObservation,
                ResolvedSequence = resolvedSequence,
            };
        }

        public static EvidenceCut RecordingClosed(EvidenceSequence sequence, RecordingCloseReason reason, long declaredEventCount, ContentId finalCheckpoint, ImmutableArray<ContentId> declaredReachableContentIds)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("E7 requires a close reason produced by a factory, not the default value.", nameof(reason));
            }

            if (declaredEventCount < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(declaredEventCount), "A closed artifact contains at least E1 and E7.");
            }

            if (finalCheckpoint.IsDefault)
            {
                throw new ArgumentException("E7 requires a non-default final checkpoint ContentId.", nameof(finalCheckpoint));
            }

            return new EvidenceCut(EvidenceCutKind.RecordingClosed, sequence)
            {
                Reason = reason,
                DeclaredEventCount = declaredEventCount,
                FinalCheckpoint = finalCheckpoint,
                DeclaredReachableContentIds = declaredReachableContentIds,
            };
        }

        public static EvidenceCut AssertionEvaluated(EvidenceSequence sequence, RuntimeIncarnationId incarnation, SourceRevision watermark, ViewContractRef view, int stateSourceTableVersion, string scope, SecurityDomainId domain, ContentId snapshot, bool completeForScope, PredicateContractRef predicate, ArgumentDigest operands, ImmutableArray<ClauseEvaluation> clauses, PredicateEvaluationOutcome outcome, ImmutableArray<string> witnessPaths)
        {
            if (incarnation.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default incarnation id.", nameof(incarnation));
            }

            if (view.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default view contract.", nameof(view));
            }

            if (stateSourceTableVersion < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stateSourceTableVersion), "State-source table version must not be negative.");
            }

            if (domain.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default security domain.", nameof(domain));
            }

            if (snapshot.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default snapshot ContentId.", nameof(snapshot));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default predicate reference.", nameof(predicate));
            }

            if (operands.IsDefault)
            {
                throw new ArgumentException("E8 requires a non-default operand digest.", nameof(operands));
            }

            return new EvidenceCut(EvidenceCutKind.AssertionEvaluated, sequence)
            {
                Incarnation = incarnation,
                Watermark = watermark,
                View = view,
                StateSourceTableVersion = stateSourceTableVersion,
                Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope)),
                Domain = domain,
                Snapshot = snapshot,
                CompleteForScope = completeForScope,
                Predicate = predicate,
                Operands = operands,
                Clauses = clauses,
                PredicateOutcome = outcome,
                WitnessPaths = witnessPaths,
            };
        }
    }
}
