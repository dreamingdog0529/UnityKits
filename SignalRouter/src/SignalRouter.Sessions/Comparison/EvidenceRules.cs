using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace UnityKits.SignalRouter.Sessions.Comparison
{
    public static class EvidenceRules
    {
        public static ImmutableArray<CheckpointKind> ComparisonBearingCheckpointKinds { get; } =
            ImmutableArray.CreateRange(new[] { CheckpointKind.RecordingOpened, CheckpointKind.Admitted, CheckpointKind.SideEffectDispatched, CheckpointKind.Terminal, CheckpointKind.ExternalMutationBarrier, CheckpointKind.PredicateArmed, CheckpointKind.PredicateResolved, CheckpointKind.RecordingClosed, CheckpointKind.AssertionEvaluated });

        public static ImmutableArray<InteractionClassification> ClassifyInteractions(SessionFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            var contaminated = CollectContaminatedOperations(facts);
            var results = new List<InteractionClassification>();
            foreach (var chain in CollectChains(facts))
            {
                if (chain.Admission == null)
                {
                    continue;
                }

                results.Add(ClassifyChain(chain, contaminated.Contains(chain.OperationId)));
            }

            return ImmutableArray.CreateRange(results);
        }

        public static ImmutableArray<RuleViolation> CheckStructure(SessionFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            var violations = new List<RuleViolation>();
            CheckInteractionStructure(facts, violations);
            CheckPredicatePairing(facts, violations);
            CheckContinuations(facts, violations);
            return ImmutableArray.CreateRange(violations);
        }

        public static ClosureCheckResult VerifyRecomputableClosure(SessionFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            var close = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.RecordingClosed).LastOrDefault();
            if (close == null)
            {
                return ClosureCheckResult.MissingClose;
            }

            if (close.DeclaredEventCount != facts.Checkpoints.Length)
            {
                return ClosureCheckResult.EventCountMismatch;
            }

            var declared = new HashSet<Digest>(close.DeclaredReachableDigests);
            var referenced = new HashSet<Digest>(CollectReferencedDigests(facts));
            foreach (var digest in referenced)
            {
                if (!declared.Contains(digest))
                {
                    return ClosureCheckResult.UnreachableDigest;
                }
            }

            foreach (var digest in declared)
            {
                if (!referenced.Contains(digest))
                {
                    return ClosureCheckResult.SurplusDeclaredDigest;
                }
            }

            return ClosureCheckResult.Verified;
        }

        public static ImmutableArray<StaticReplayHazard> ScanStaticReplayHazards(SessionFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            var hazards = new List<StaticReplayHazard>();
            var contaminated = CollectContaminatedOperations(facts);

            foreach (var chain in CollectChains(facts))
            {
                if (chain.Admission == null)
                {
                    continue;
                }

                if (chain.Dispatch != null && chain.Terminal == null)
                {
                    hazards.Add(new StaticReplayHazard(StaticReplayHazardKind.OutcomeUnknownShape, chain.Dispatch.Sequence, chain.OperationId));
                }

                if (chain.Dispatch != null && contaminated.Contains(chain.OperationId))
                {
                    hazards.Add(new StaticReplayHazard(StaticReplayHazardKind.ContaminatedEffect, chain.Dispatch.Sequence, chain.OperationId, reason: OutcomeReason.Contamination));
                }

                if (chain.Terminal?.Cancellation != null)
                {
                    var entryPosition = chain.Dispatch?.Sequence ?? chain.Terminal.Sequence;
                    if (chain.Terminal.Cancellation.Phase == CancellationPhase.DuringEffect)
                    {
                        hazards.Add(new StaticReplayHazard(StaticReplayHazardKind.DuringEffectCancellation, entryPosition, chain.OperationId, reason: OutcomeReason.CancellationTiming));
                    }
                    else if (chain.Terminal.Cancellation.Phase == CancellationPhase.AfterEffect && chain.Terminal.Outcome == InteractionOutcome.Cancelled)
                    {
                        hazards.Add(new StaticReplayHazard(StaticReplayHazardKind.CancelledAfterEffectTerminal, entryPosition, chain.OperationId, reason: OutcomeReason.CancellationTiming));
                    }
                }
            }

            var armedByOperation = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateArmed).GroupBy(checkpoint => checkpoint.OperationId).ToDictionary(group => group.Key, group => group.First());
            foreach (var resolved in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateResolved))
            {
                if (resolved.Resolution == PredicateResolution.Satisfied)
                {
                    continue;
                }

                var position = armedByOperation.TryGetValue(resolved.OperationId, out var armed) ? armed.Sequence : resolved.Sequence;
                hazards.Add(new StaticReplayHazard(StaticReplayHazardKind.PredicateResolutionNotSatisfied, position, operation: resolved.OperationId, reason: resolved.Resolution == PredicateResolution.Faulted ? OutcomeReason.PredicateFault : (OutcomeReason?)null));
            }

            hazards.Sort((left, right) => left.Position.CompareTo(right.Position));
            return ImmutableArray.CreateRange(hazards);
        }

        public static SessionClassification ClassifySession(SessionFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            var interactions = ClassifyInteractions(facts);
            var violations = CheckStructure(facts);
            var closure = VerifyRecomputableClosure(facts);
            var hazards = ScanStaticReplayHazards(facts);

            var outcome = DecideOutcome(facts, violations, closure);
            return new SessionClassification(outcome, interactions, violations, closure, hazards);
        }

        private static RecordingOutcome DecideOutcome(SessionFacts facts, ImmutableArray<RuleViolation> violations, ClosureCheckResult closure)
        {
            var opens = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.RecordingOpened).ToList();
            if (!facts.BaseSnapshotDurable || opens.Count == 0)
            {
                return RecordingOutcome.OpenFailed;
            }

            var closes = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.RecordingClosed).ToList();
            if (closes.Count == 0)
            {
                return RecordingOutcome.Interrupted;
            }

            if (!IsStreamSound(facts, opens.Count, closes.Count))
            {
                return RecordingOutcome.Interrupted;
            }

            if (closure != ClosureCheckResult.Verified || facts.ExternalIntegrityFailure)
            {
                return RecordingOutcome.Interrupted;
            }

            var close = closes[0];
            if (!close.Reason.IsCompleted)
            {
                return RecordingOutcome.Incomplete(close.Reason.Reason);
            }

            return violations.Length > 0 ? RecordingOutcome.Interrupted : RecordingOutcome.Completed;
        }

        private static bool IsStreamSound(SessionFacts facts, int openCount, int closeCount)
        {
            if (openCount != 1 || closeCount > 1)
            {
                return false;
            }

            if (facts.Checkpoints.Length == 0 || facts.Checkpoints[0].Kind != CheckpointKind.RecordingOpened)
            {
                return false;
            }

            if (closeCount == 1 && facts.Checkpoints[facts.Checkpoints.Length - 1].Kind != CheckpointKind.RecordingClosed)
            {
                return false;
            }

            for (var i = 1; i < facts.Checkpoints.Length; i++)
            {
                if (facts.Checkpoints[i].Sequence <= facts.Checkpoints[i - 1].Sequence)
                {
                    return false;
                }
            }

            return true;
        }

        private static InteractionClassification ClassifyChain(InteractionChain chain, bool contaminated)
        {
            InteractionShape shape;
            InteractionOutcome readerOutcome;
            var evidenceIncomplete = false;
            var stopsBeforeEffect = false;

            if (chain.Terminal != null)
            {
                shape = chain.Dispatch != null ? InteractionShape.TerminalWithEffect : InteractionShape.TerminalWithoutEffect;
                readerOutcome = chain.Terminal.Outcome;
                if (chain.Terminal.Cancellation != null && (chain.Terminal.Cancellation.Phase == CancellationPhase.DuringEffect || (chain.Terminal.Cancellation.Phase == CancellationPhase.AfterEffect && chain.Terminal.Outcome == InteractionOutcome.Cancelled)))
                {
                    stopsBeforeEffect = true;
                }
            }
            else if (chain.Dispatch != null)
            {
                shape = InteractionShape.DispatchedWithoutTerminal;
                readerOutcome = InteractionOutcome.OutcomeUnknown;
                evidenceIncomplete = true;
                stopsBeforeEffect = true;
            }
            else
            {
                shape = InteractionShape.AdmittedOnly;
                readerOutcome = InteractionOutcome.OutcomeUnknown;
                evidenceIncomplete = true;
            }

            if (contaminated && chain.Dispatch != null)
            {
                stopsBeforeEffect = true;
            }

            return new InteractionClassification(chain.OperationId, shape, readerOutcome, evidenceIncomplete, contaminated, stopsBeforeEffect);
        }

        private static void CheckInteractionStructure(SessionFacts facts, List<RuleViolation> violations)
        {
            var admittedOperations = new HashSet<OperationId>(facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Admitted).Select(checkpoint => checkpoint.OperationId));

            foreach (var orphan in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.SideEffectDispatched).Where(checkpoint => !admittedOperations.Contains(checkpoint.OperationId)))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "SideEffectDispatched without a preceding Admitted for its OperationId", orphan.OperationId));
            }

            foreach (var orphan in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Terminal).Where(checkpoint => !admittedOperations.Contains(checkpoint.OperationId)))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "Terminal without a preceding Admitted for its OperationId", orphan.OperationId));
            }

            foreach (var chain in CollectChains(facts))
            {
                if (chain.DuplicateCheckpoints)
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, "Duplicate interaction checkpoint for one OperationId", chain.OperationId));
                }

                if (chain.OutOfOrder)
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, "Interaction checkpoints out of order", chain.OperationId));
                }

                if (chain.Terminal != null && chain.Terminal.SideEffectDispatched != (chain.Dispatch != null))
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, "Terminal dispatch flag disagrees with SideEffectDispatched presence", chain.OperationId));
                }

                if (chain.Terminal == null)
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, chain.Dispatch != null ? "Dispatched interaction without terminal" : "Admitted interaction without terminal", chain.OperationId));
                }

                if (chain.Admission != null)
                {
                    if (chain.Dispatch != null && chain.Dispatch.LogicalOrder != chain.Admission.LogicalOrder)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R1, "SideEffectDispatched logical order disagrees with its Admitted checkpoint", chain.OperationId));
                    }

                    if (chain.Terminal != null && chain.Terminal.LogicalOrder != chain.Admission.LogicalOrder)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R1, "Terminal logical order disagrees with its Admitted checkpoint", chain.OperationId));
                    }
                }
            }

            CheckLogicalOrderMonotonic(facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Admitted).Select(checkpoint => (checkpoint.LogicalOrder, checkpoint.OperationId)), "Admitted checkpoints out of logical order", violations);
            CheckLogicalOrderMonotonic(facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.SideEffectDispatched).Select(checkpoint => (checkpoint.LogicalOrder, checkpoint.OperationId)), "SideEffectDispatched checkpoints out of logical order", violations);
            CheckLogicalOrderMonotonic(facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Terminal).Select(checkpoint => (checkpoint.LogicalOrder, checkpoint.OperationId)), "Terminal checkpoints out of logical order", violations);
        }

        private static void CheckLogicalOrderMonotonic(IEnumerable<(long Order, OperationId Operation)> checkpoints, string description, List<RuleViolation> violations)
        {
            long? previous = null;
            foreach (var (order, operation) in checkpoints)
            {
                if (previous.HasValue && order <= previous.Value)
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, description, operation));
                }

                previous = order;
            }
        }

        private static void CheckPredicatePairing(SessionFacts facts, List<RuleViolation> violations)
        {
            var armedGroups = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateArmed).GroupBy(checkpoint => checkpoint.OperationId).ToList();
            var resolvedGroups = facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.PredicateResolved).GroupBy(checkpoint => checkpoint.OperationId).ToList();
            var armedOperations = new HashSet<OperationId>(armedGroups.Select(group => group.Key));
            var resolvedOperations = new HashSet<OperationId>(resolvedGroups.Select(group => group.Key));

            foreach (var group in armedGroups.Where(group => group.Count() > 1))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "Duplicate PredicateArmed for one OperationId", operation: group.Key));
            }

            foreach (var group in resolvedGroups.Where(group => group.Count() > 1))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "Duplicate PredicateResolved for one OperationId", operation: group.Key));
            }

            foreach (var operation in armedOperations.Where(operation => !resolvedOperations.Contains(operation)))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "PredicateArmed without a matching PredicateResolved", operation: operation));
            }

            foreach (var operation in resolvedOperations.Where(operation => !armedOperations.Contains(operation)))
            {
                violations.Add(new RuleViolation(ShapeRule.R1, "PredicateResolved without a matching PredicateArmed", operation: operation));
            }

            var firstArmed = armedGroups.ToDictionary(group => group.Key, group => group.First());
            foreach (var group in resolvedGroups)
            {
                if (firstArmed.TryGetValue(group.Key, out var armed) && group.First().Sequence <= armed.Sequence)
                {
                    violations.Add(new RuleViolation(ShapeRule.R1, "PredicateResolved precedes its PredicateArmed", operation: group.Key));
                }
            }
        }

        private static void CheckContinuations(SessionFacts facts, List<RuleViolation> violations)
        {
            var chains = CollectChains(facts).ToDictionary(chain => chain.OperationId);
            var childrenByLink = new Dictionary<(OperationId Parent, int Ordinal), List<EvidenceCheckpoint>>();
            foreach (var admission in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Admitted))
            {
                var link = admission.Context.Causality.Continuation;
                if (link == null)
                {
                    continue;
                }

                var key = (link.Value.ParentOperationId, link.Value.ContinuationOrdinal);
                if (!childrenByLink.TryGetValue(key, out var list))
                {
                    list = new List<EvidenceCheckpoint>();
                    childrenByLink[key] = list;
                }

                list.Add(admission);
            }

            var committedLinks = new HashSet<(OperationId Parent, int Ordinal)>();
            foreach (var parent in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.Terminal))
            {
                foreach (var continuation in parent.Continuations)
                {
                    var key = (parent.OperationId, continuation.Ordinal);
                    committedLinks.Add(key);
                    if (!childrenByLink.TryGetValue(key, out var children) || children.Count == 0)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R3, "Unresolved continuation commitment", parent.OperationId));
                        continue;
                    }

                    if (children.Count > 1)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R3, "Duplicate children for one continuation commitment", parent.OperationId));
                    }

                    var child = children[0];
                    if (!child.Context.Causality.Continuation!.Value.SemanticDigest.Equals(continuation.SemanticDigest))
                    {
                        violations.Add(new RuleViolation(ShapeRule.R3, "Continuation semantic digest mismatch", child.OperationId));
                    }

                    if (child.Sequence <= parent.Sequence)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R3, "Continuation child admitted before its parent terminal", child.OperationId));
                    }

                    if (!chains.TryGetValue(child.OperationId, out var childChain) || childChain.Terminal == null)
                    {
                        violations.Add(new RuleViolation(ShapeRule.R3, "Continuation child without a terminal", child.OperationId));
                    }
                }
            }

            foreach (var entry in childrenByLink.Where(entry => !committedLinks.Contains(entry.Key)))
            {
                foreach (var child in entry.Value)
                {
                    violations.Add(new RuleViolation(ShapeRule.R3, "Continuation child without a matching commitment", child.OperationId));
                }
            }
        }

        private static HashSet<OperationId> CollectContaminatedOperations(SessionFacts facts)
        {
            var contaminated = new HashSet<OperationId>();
            foreach (var barrier in facts.Checkpoints.Where(checkpoint => checkpoint.Kind == CheckpointKind.ExternalMutationBarrier))
            {
                foreach (var operation in barrier.ContaminatedOperations)
                {
                    contaminated.Add(operation);
                }
            }

            return contaminated;
        }

        private static IEnumerable<Digest> CollectReferencedDigests(SessionFacts facts)
        {
            foreach (var checkpoint in facts.Checkpoints)
            {
                foreach (var digest in ReferencedDigests(checkpoint))
                {
                    yield return digest;
                }
            }
        }

        public static IEnumerable<Digest> ReferencedDigests(EvidenceCheckpoint checkpoint)
        {
            if (checkpoint == null)
            {
                throw new ArgumentNullException(nameof(checkpoint));
            }

            switch (checkpoint.Kind)
            {
                case CheckpointKind.RecordingOpened:
                    yield return checkpoint.BaseSnapshotDigest;
                    break;
                case CheckpointKind.SideEffectDispatched:
                    yield return checkpoint.BeforeViewDigest;
                    break;
                case CheckpointKind.Terminal:
                    yield return checkpoint.AfterViewDigest;
                    break;
                case CheckpointKind.PredicateResolved:
                    yield return checkpoint.WitnessOrFinalObservation;
                    break;
                case CheckpointKind.AssertionEvaluated:
                    yield return checkpoint.SnapshotDigest;
                    break;
                case CheckpointKind.RecordingClosed:
                    yield return checkpoint.FinalCheckpointDigest;
                    break;
            }
        }

        private static List<InteractionChain> CollectChains(SessionFacts facts)
        {
            var chains = new Dictionary<OperationId, InteractionChain>();
            var order = new List<InteractionChain>();
            foreach (var checkpoint in facts.Checkpoints)
            {
                if (checkpoint.Kind != CheckpointKind.Admitted && checkpoint.Kind != CheckpointKind.SideEffectDispatched && checkpoint.Kind != CheckpointKind.Terminal)
                {
                    continue;
                }

                var operationId = checkpoint.OperationId;
                if (!chains.TryGetValue(operationId, out var chain))
                {
                    chain = new InteractionChain(operationId);
                    chains[operationId] = chain;
                    order.Add(chain);
                }

                chain.Accept(checkpoint);
            }

            return order;
        }

        private sealed class InteractionChain
        {
            internal InteractionChain(OperationId operationId)
            {
                OperationId = operationId;
            }

            internal OperationId OperationId { get; }

            internal EvidenceCheckpoint? Admission { get; private set; }

            internal EvidenceCheckpoint? Dispatch { get; private set; }

            internal EvidenceCheckpoint? Terminal { get; private set; }

            internal bool DuplicateCheckpoints { get; private set; }

            internal bool OutOfOrder { get; private set; }

            internal void Accept(EvidenceCheckpoint checkpoint)
            {
                switch (checkpoint.Kind)
                {
                    case CheckpointKind.Admitted:
                        if (Admission != null)
                        {
                            DuplicateCheckpoints = true;
                        }
                        else
                        {
                            Admission = checkpoint;
                            if (Dispatch != null || Terminal != null)
                            {
                                OutOfOrder = true;
                            }
                        }

                        break;
                    case CheckpointKind.SideEffectDispatched:
                        if (Dispatch != null)
                        {
                            DuplicateCheckpoints = true;
                        }
                        else
                        {
                            Dispatch = checkpoint;
                            if (Terminal != null)
                            {
                                OutOfOrder = true;
                            }
                        }

                        break;
                    case CheckpointKind.Terminal:
                        if (Terminal != null)
                        {
                            DuplicateCheckpoints = true;
                        }
                        else
                        {
                            Terminal = checkpoint;
                        }

                        break;
                }
            }
        }
    }
}
