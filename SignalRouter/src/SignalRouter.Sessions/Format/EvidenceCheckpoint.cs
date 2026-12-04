using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Sessions
{
    public enum CheckpointKind
    {
        RecordingOpened,

        Admitted,

        SideEffectDispatched,

        Terminal,

        ExternalMutationBarrier,

        PredicateArmed,

        PredicateResolved,

        RecordingClosed,

        AssertionEvaluated,
    }

    public sealed class EvidenceCheckpoint
    {
        private EvidenceCheckpoint(CheckpointKind kind, long sequence)
        {
            if (sequence < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sequence), "Checkpoint sequence must be non-negative.");
            }

            Kind = kind;
            Sequence = sequence;
        }

        public CheckpointKind Kind { get; }

        public long Sequence { get; }

        public string ProfileId { get; private set; } = string.Empty;

        public string ProfileVersion { get; private set; } = string.Empty;

        public string RecordViewId { get; private set; } = string.Empty;

        public string RecordViewVersion { get; private set; } = string.Empty;

        public string RedactionPolicyId { get; private set; } = string.Empty;

        public ImmutableArray<CompletionBinding> CompletionBindings { get; private set; }

        public ImmutableArray<StateSourceBinding> StateSourceContracts { get; private set; }

        public ImmutableArray<RecordedPredicateDescriptor> RecordedPredicates { get; private set; }

        public Digest BaseSnapshotDigest { get; private set; }

        public string InstanceId { get; private set; } = string.Empty;

        public OperationId OperationId { get; private set; }

        public long LogicalOrder { get; private set; }

        public Digest SemanticDigest { get; private set; }

        public CapabilityInvocation Invocation { get; private set; } = null!;

        public RecordedArguments Arguments { get; private set; } = null!;

        public ResolvedTarget ResolvedTarget { get; private set; }

        public InvocationContext Context { get; private set; } = null!;

        public long Watermark { get; private set; }

        public Digest BeforeViewDigest { get; private set; }

        public bool ReusedCheckpointBlob { get; private set; }

        public InteractionOutcome Outcome { get; private set; }

        public bool SideEffectDispatched { get; private set; }

        public Digest AfterViewDigest { get; private set; }

        public OutcomeReason? RejectionReason { get; private set; }

        public OutcomeReason? FaultCode { get; private set; }

        public CompletionEvidence? CompletionEvidence { get; private set; }

        public PostconditionResult? Postcondition { get; private set; }

        public CancellationEvidence? Cancellation { get; private set; }

        public ImmutableArray<PendingContinuation> Continuations { get; private set; }

        public long LastKnownCleanCheckpoint { get; private set; }

        public long FirstObservedCheckpoint { get; private set; }

        public long RevisionAtDetection { get; private set; }

        public string SourceHint { get; private set; } = string.Empty;

        public ImmutableArray<OperationId> ContaminatedOperations { get; private set; }

        public RecordedPredicateDescriptor Predicate { get; private set; }

        public Digest OperandsDigest { get; private set; }

        public string ViewScopeId { get; private set; } = string.Empty;

        public string ViewScopeVersion { get; private set; } = string.Empty;

        public string ObservationScope { get; private set; } = string.Empty;

        public Causality Causality { get; private set; } = null!;

        public long ArmedSequence { get; private set; }

        public PredicateResolution Resolution { get; private set; }

        public Digest WitnessOrFinalObservation { get; private set; }

        public long ResolvedSequence { get; private set; }

        public RecordingCloseReason Reason { get; private set; }

        public long DeclaredEventCount { get; private set; }

        public Digest FinalCheckpointDigest { get; private set; }

        public ImmutableArray<Digest> DeclaredReachableDigests { get; private set; }

        public string ViewId { get; private set; } = string.Empty;

        public string ViewVersion { get; private set; } = string.Empty;

        public int StateSourceTableVersion { get; private set; }

        public string Scope { get; private set; } = string.Empty;

        public string Domain { get; private set; } = string.Empty;

        public Digest SnapshotDigest { get; private set; }

        public bool CompleteForScope { get; private set; }

        public ImmutableArray<ClauseEvaluation> Clauses { get; private set; }

        public PredicateEvaluationOutcome PredicateOutcome { get; private set; }

        public ImmutableArray<string> WitnessPaths { get; private set; }

        public static EvidenceCheckpoint RecordingOpened(long sequence, string profileId, string profileVersion, string recordViewId, string recordViewVersion, string redactionPolicyId, ImmutableArray<CompletionBinding> completionBindings, ImmutableArray<StateSourceBinding> stateSourceContracts, ImmutableArray<RecordedPredicateDescriptor> recordedPredicates, string instanceId, Digest baseSnapshotDigest)
        {
            if (baseSnapshotDigest.IsDefault)
            {
                throw new ArgumentException("RecordingOpened requires a non-default base snapshot Digest.", nameof(baseSnapshotDigest));
            }

            return new EvidenceCheckpoint(CheckpointKind.RecordingOpened, sequence)
            {
                ProfileId = ContractGrammar.ValidateIdentifier(profileId, nameof(profileId)),
                ProfileVersion = ContractGrammar.ValidateVersion(profileVersion, nameof(profileVersion)),
                RecordViewId = ContractGrammar.ValidateIdentifier(recordViewId, nameof(recordViewId)),
                RecordViewVersion = ContractGrammar.ValidateVersion(recordViewVersion, nameof(recordViewVersion)),
                RedactionPolicyId = ContractGrammar.ValidateIdentifier(redactionPolicyId, nameof(redactionPolicyId)),
                CompletionBindings = completionBindings.IsDefault ? ImmutableArray<CompletionBinding>.Empty : completionBindings,
                StateSourceContracts = stateSourceContracts.IsDefault ? ImmutableArray<StateSourceBinding>.Empty : stateSourceContracts,
                RecordedPredicates = recordedPredicates.IsDefault ? ImmutableArray<RecordedPredicateDescriptor>.Empty : recordedPredicates,
                InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId)),
                BaseSnapshotDigest = baseSnapshotDigest,
            };
        }

        public static EvidenceCheckpoint Admitted(long sequence, OperationId operationId, long logicalOrder, Digest semanticDigest, CapabilityInvocation invocation, RecordedArguments arguments, ResolvedTarget resolvedTarget, InvocationContext context)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Admitted requires a non-default OperationId.", nameof(operationId));
            }

            if (logicalOrder < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalOrder), "Logical order must be non-negative.");
            }

            if (semanticDigest.IsDefault)
            {
                throw new ArgumentException("Admitted requires a non-default semantic digest.", nameof(semanticDigest));
            }

            if (resolvedTarget.IsDefault)
            {
                throw new ArgumentException("Admitted requires a non-default resolved target.", nameof(resolvedTarget));
            }

            if (invocation == null)
            {
                throw new ArgumentNullException(nameof(invocation));
            }

            if (arguments == null)
            {
                throw new ArgumentNullException(nameof(arguments));
            }

            if (!InvocationCanonicalizer.DigestOf(arguments).Equals(invocation.ArgumentDigest))
            {
                throw new ArgumentException("The recorded arguments do not re-digest to the invocation's argument digest.", nameof(arguments));
            }

            return new EvidenceCheckpoint(CheckpointKind.Admitted, sequence)
            {
                OperationId = operationId,
                LogicalOrder = logicalOrder,
                SemanticDigest = semanticDigest,
                Invocation = invocation,
                Arguments = arguments,
                ResolvedTarget = resolvedTarget,
                Context = context ?? throw new ArgumentNullException(nameof(context)),
            };
        }

        public static EvidenceCheckpoint Dispatched(long sequence, OperationId operationId, long logicalOrder, long watermark, Digest beforeViewDigest, bool reusedCheckpointBlob)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("SideEffectDispatched requires a non-default OperationId.", nameof(operationId));
            }

            if (logicalOrder < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalOrder), "Logical order must be non-negative.");
            }

            if (watermark < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(watermark), "Watermark must be non-negative.");
            }

            if (beforeViewDigest.IsDefault)
            {
                throw new ArgumentException("SideEffectDispatched requires a non-default before-view Digest.", nameof(beforeViewDigest));
            }

            return new EvidenceCheckpoint(CheckpointKind.SideEffectDispatched, sequence)
            {
                OperationId = operationId,
                LogicalOrder = logicalOrder,
                Watermark = watermark,
                BeforeViewDigest = beforeViewDigest,
                ReusedCheckpointBlob = reusedCheckpointBlob,
            };
        }

        public static EvidenceCheckpoint Terminal(long sequence, OperationId operationId, long logicalOrder, InteractionOutcome outcome, bool sideEffectDispatched, Digest afterViewDigest, OutcomeReason? rejectionReason = null, OutcomeReason? faultCode = null, CompletionEvidence? completionEvidence = null, PostconditionResult? postcondition = null, CancellationEvidence? cancellation = null, ImmutableArray<PendingContinuation>? continuations = null)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Terminal requires a non-default OperationId.", nameof(operationId));
            }

            if (logicalOrder < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalOrder), "Logical order must be non-negative.");
            }

            if (outcome == InteractionOutcome.OutcomeUnknown)
            {
                throw new ArgumentException("A Terminal checkpoint never records OutcomeUnknown; that terminal is the reader's answer for a missing terminal.", nameof(outcome));
            }

            if (afterViewDigest.IsDefault)
            {
                throw new ArgumentException("Terminal requires a non-default after-view Digest.", nameof(afterViewDigest));
            }

            if (outcome == InteractionOutcome.Rejected)
            {
                if (sideEffectDispatched)
                {
                    throw new ArgumentException("Rejected requires sideEffectDispatched = false.", nameof(sideEffectDispatched));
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

                if (!sideEffectDispatched && faultCode.Value != OutcomeReason.EvidenceUnavailable)
                {
                    throw new ArgumentException("Only the pre-effect evidence failure (EvidenceUnavailable) may fault without a dispatched side effect.", nameof(faultCode));
                }

                if (sideEffectDispatched && faultCode.Value == OutcomeReason.EvidenceUnavailable)
                {
                    throw new ArgumentException("EvidenceUnavailable names the pre-effect evidence failure; it implies no dispatched side effect.", nameof(faultCode));
                }
            }
            else if (faultCode != null)
            {
                throw new ArgumentException("Only a Faulted terminal carries a fault code.", nameof(faultCode));
            }

            if (outcome == InteractionOutcome.Succeeded)
            {
                if (!sideEffectDispatched)
                {
                    throw new ArgumentException("A Succeeded terminal implies a dispatched side effect.", nameof(sideEffectDispatched));
                }

                if (completionEvidence == null)
                {
                    throw new ArgumentException("A Succeeded terminal requires completion evidence.", nameof(completionEvidence));
                }
            }
            else if (completionEvidence != null)
            {
                throw new ArgumentException("Completion evidence is required exactly for Succeeded.", nameof(completionEvidence));
            }

            if (outcome == InteractionOutcome.Cancelled && cancellation == null)
            {
                throw new ArgumentException("A Cancelled terminal requires cancellation evidence.", nameof(cancellation));
            }

            if (cancellation != null && cancellation.SideEffectDispatched != sideEffectDispatched)
            {
                throw new ArgumentException("Cancellation evidence must agree with the terminal's dispatch flag.", nameof(cancellation));
            }

            var postconditionFailed = postcondition == PostconditionResult.False || postcondition == PostconditionResult.TimedOut || postcondition == PostconditionResult.Unknown;
            var isPostconditionFault = faultCode != null && faultCode.Value == OutcomeReason.CompletionPostconditionNotSatisfied;
            if (isPostconditionFault && !postconditionFailed)
            {
                throw new ArgumentException("Faulted(CompletionPostconditionNotSatisfied) requires the failing postcondition detail.", nameof(postcondition));
            }

            if (postconditionFailed && !isPostconditionFault)
            {
                throw new ArgumentException("A failing postcondition detail terminates the interaction Faulted(CompletionPostconditionNotSatisfied).", nameof(postcondition));
            }

            if (continuations != null && !continuations.Value.IsDefault)
            {
                var ordinals = new HashSet<int>();
                foreach (var continuation in continuations.Value)
                {
                    if (!ordinals.Add(continuation.Ordinal))
                    {
                        throw new ArgumentException("Continuation ordinals must be unique within one terminal.", nameof(continuations));
                    }
                }
            }

            return new EvidenceCheckpoint(CheckpointKind.Terminal, sequence)
            {
                OperationId = operationId,
                LogicalOrder = logicalOrder,
                Outcome = outcome,
                SideEffectDispatched = sideEffectDispatched,
                AfterViewDigest = afterViewDigest,
                RejectionReason = rejectionReason,
                FaultCode = faultCode,
                CompletionEvidence = completionEvidence,
                Postcondition = postcondition,
                Cancellation = cancellation,
                Continuations = continuations == null || continuations.Value.IsDefault ? ImmutableArray<PendingContinuation>.Empty : continuations.Value,
            };
        }

        public static EvidenceCheckpoint ExternalMutationBarrier(long sequence, long lastKnownCleanCheckpoint, long firstObservedCheckpoint, long revisionAtDetection, string sourceHint, ImmutableArray<OperationId> contaminatedOperations)
        {
            if (firstObservedCheckpoint < lastKnownCleanCheckpoint)
            {
                throw new ArgumentException("A contamination interval cannot end before it begins.", nameof(firstObservedCheckpoint));
            }

            return new EvidenceCheckpoint(CheckpointKind.ExternalMutationBarrier, sequence)
            {
                LastKnownCleanCheckpoint = lastKnownCleanCheckpoint,
                FirstObservedCheckpoint = firstObservedCheckpoint,
                RevisionAtDetection = revisionAtDetection,
                SourceHint = ContractGrammar.ValidateIdentifier(sourceHint, nameof(sourceHint)),
                ContaminatedOperations = contaminatedOperations.IsDefault ? ImmutableArray<OperationId>.Empty : contaminatedOperations,
            };
        }

        public static EvidenceCheckpoint PredicateArmed(long sequence, OperationId operationId, RecordedPredicateDescriptor predicate, Digest operandsDigest, Digest semanticDigest, string viewScopeId, string viewScopeVersion, string observationScope, Causality causality, long armedSequence)
        {
            ContractGrammar.ValidateIdentifier(observationScope, nameof(observationScope));
            if (operationId.IsDefault)
            {
                throw new ArgumentException("PredicateArmed requires a non-default OperationId.", nameof(operationId));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("PredicateArmed requires a non-default predicate descriptor.", nameof(predicate));
            }

            if (operandsDigest.IsDefault)
            {
                throw new ArgumentException("PredicateArmed requires a non-default operands digest.", nameof(operandsDigest));
            }

            if (semanticDigest.IsDefault)
            {
                throw new ArgumentException("PredicateArmed requires a non-default semantic digest.", nameof(semanticDigest));
            }

            return new EvidenceCheckpoint(CheckpointKind.PredicateArmed, sequence)
            {
                OperationId = operationId,
                Predicate = predicate,
                OperandsDigest = operandsDigest,
                SemanticDigest = semanticDigest,
                ViewScopeId = ContractGrammar.ValidateIdentifier(viewScopeId, nameof(viewScopeId)),
                ViewScopeVersion = ContractGrammar.ValidateVersion(viewScopeVersion, nameof(viewScopeVersion)),
                ObservationScope = observationScope,
                Causality = causality ?? throw new ArgumentNullException(nameof(causality)),
                ArmedSequence = armedSequence,
            };
        }

        public static EvidenceCheckpoint PredicateResolved(long sequence, OperationId operationId, PredicateResolution outcome, Digest witnessOrFinalObservation, long resolvedSequence)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("PredicateResolved requires a non-default OperationId.", nameof(operationId));
            }

            if (witnessOrFinalObservation.IsDefault)
            {
                throw new ArgumentException("PredicateResolved requires the witness or final-observation Digest.", nameof(witnessOrFinalObservation));
            }

            return new EvidenceCheckpoint(CheckpointKind.PredicateResolved, sequence)
            {
                OperationId = operationId,
                Resolution = outcome,
                WitnessOrFinalObservation = witnessOrFinalObservation,
                ResolvedSequence = resolvedSequence,
            };
        }

        public static EvidenceCheckpoint RecordingClosed(long sequence, RecordingCloseReason reason, long declaredEventCount, Digest finalCheckpointDigest, ImmutableArray<Digest> declaredReachableDigests)
        {
            if (reason.IsDefault)
            {
                throw new ArgumentException("RecordingClosed requires a non-default close reason.", nameof(reason));
            }

            if (declaredEventCount < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(declaredEventCount), "A closed session contains at least RecordingOpened and RecordingClosed.");
            }

            if (finalCheckpointDigest.IsDefault)
            {
                throw new ArgumentException("RecordingClosed requires a non-default final checkpoint Digest.", nameof(finalCheckpointDigest));
            }

            return new EvidenceCheckpoint(CheckpointKind.RecordingClosed, sequence)
            {
                Reason = reason,
                DeclaredEventCount = declaredEventCount,
                FinalCheckpointDigest = finalCheckpointDigest,
                DeclaredReachableDigests = declaredReachableDigests.IsDefault ? ImmutableArray<Digest>.Empty : declaredReachableDigests,
            };
        }

        public static EvidenceCheckpoint AssertionEvaluated(long sequence, string instanceId, long watermark, string viewId, string viewVersion, int stateSourceTableVersion, string scope, string domain, Digest snapshotDigest, bool completeForScope, RecordedPredicateDescriptor predicate, Digest operandsDigest, ImmutableArray<ClauseEvaluation> clauses, PredicateEvaluationOutcome outcome, ImmutableArray<string> witnessPaths)
        {
            if (stateSourceTableVersion < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(stateSourceTableVersion), "State-source table version must not be negative.");
            }

            if (snapshotDigest.IsDefault)
            {
                throw new ArgumentException("AssertionEvaluated requires a non-default snapshot Digest.", nameof(snapshotDigest));
            }

            if (predicate.IsDefault)
            {
                throw new ArgumentException("AssertionEvaluated requires a non-default predicate descriptor.", nameof(predicate));
            }

            if (operandsDigest.IsDefault)
            {
                throw new ArgumentException("AssertionEvaluated requires a non-default operands digest.", nameof(operandsDigest));
            }

            return new EvidenceCheckpoint(CheckpointKind.AssertionEvaluated, sequence)
            {
                InstanceId = ContractGrammar.ValidateIdentifier(instanceId, nameof(instanceId)),
                Watermark = watermark,
                ViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId)),
                ViewVersion = ContractGrammar.ValidateVersion(viewVersion, nameof(viewVersion)),
                StateSourceTableVersion = stateSourceTableVersion,
                Scope = ContractGrammar.ValidateIdentifier(scope, nameof(scope)),
                Domain = ContractGrammar.ValidateIdentifier(domain, nameof(domain)),
                SnapshotDigest = snapshotDigest,
                CompleteForScope = completeForScope,
                Predicate = predicate,
                OperandsDigest = operandsDigest,
                Clauses = clauses.IsDefault ? ImmutableArray<ClauseEvaluation>.Empty : clauses,
                PredicateOutcome = outcome,
                WitnessPaths = witnessPaths.IsDefault ? ImmutableArray<string>.Empty : witnessPaths,
            };
        }
    }
}
