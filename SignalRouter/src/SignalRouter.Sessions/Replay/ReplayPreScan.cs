using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public static class ReplayPreScan
    {
        public static PreScanResult Scan(byte[] artifact, ArtifactReadLimits limits, ReplayAllowlist allowlist, ComparisonVocabulary vocabulary, ISecretReferenceResolver? secretResolver, ReplayTrustOptions trust)
        {
            if (artifact == null)
            {
                throw new ArgumentNullException(nameof(artifact));
            }

            if (limits == null)
            {
                throw new ArgumentNullException(nameof(limits));
            }

            if (allowlist == null)
            {
                throw new ArgumentNullException(nameof(allowlist));
            }

            if (vocabulary == null)
            {
                throw new ArgumentNullException(nameof(vocabulary));
            }

            if (trust == null)
            {
                throw new ArgumentNullException(nameof(trust));
            }

            if (trust.Provenance != ArtifactProvenance.Trusted && !trust.AcceptUntrustedArtifacts)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.UntrustedProvenance));
            }

            ArtifactReadResult reading;
            try
            {
                reading = ArtifactReader.Read(artifact, limits);
            }
            catch (RecordingFormatException exception)
            {
                return PreScanResult.Refused(new ReplayRefusal(string.Equals(exception.Code, "OverBudget", StringComparison.Ordinal) ? ReplayRefusalCodes.ResourceLimit : ReplayRefusalCodes.ArtifactIntegrity));
            }

            if (reading.IntegrityFailure)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
            }

            var classification = EvidenceRules.ClassifyArtifact(reading.Facts);
            if (classification.Outcome.Kind == RecordingOutcomeKind.OpenFailed)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.OpenFailed));
            }

            if (reading.Profile == null)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
            }

            for (var index = 0; index < classification.Violations.Length; index++)
            {
                if (!IsHonestIncoverage(classification.Violations[index]))
                {
                    return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
                }
            }

            if (classification.Closure != ClosureCheckResult.Verified && classification.Closure != ClosureCheckResult.MissingClose)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
            }

            var resolution = ProfileResolver.Resolve(reading.Profile, allowlist.SupportedProfile, vocabulary);
            if (!resolution.IsResolved)
            {
                return PreScanResult.Incomparable(resolution.IncomparableReason!.Value);
            }

            var opened = FindOpened(reading.Cuts);
            if (opened == null)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
            }

            var allowlistRefusal = CheckAllowlist(opened, reading.Cuts, allowlist);
            if (allowlistRefusal != null)
            {
                return PreScanResult.Refused(allowlistRefusal);
            }

            var entries = BuildEntries(reading.Cuts, out var structural);
            if (structural)
            {
                return PreScanResult.Refused(new ReplayRefusal(ReplayRefusalCodes.ArtifactIntegrity));
            }

            var stop = PlanStop(reading.Cuts, classification, entries, secretResolver);
            return PreScanResult.Planned(new ReplayPlan(opened, resolution.Effective!, classification, entries, stop, reading));
        }

        private static bool IsHonestIncoverage(RuleViolation violation) => string.Equals(violation.Description, "Permitted interaction without terminal", StringComparison.Ordinal) || string.Equals(violation.Description, "Admitted interaction without terminal", StringComparison.Ordinal) || string.Equals(violation.Description, "PredicateArmed without a matching PredicateResolved", StringComparison.Ordinal);

        private static EvidenceCut? FindOpened(ImmutableArray<EvidenceCut> cuts)
        {
            for (var index = 0; index < cuts.Length; index++)
            {
                if (cuts[index] is EvidenceCut opened && opened.Kind == EvidenceCutKind.RecordingOpened)
                {
                    return opened;
                }
            }

            return null;
        }

        private static ReplayRefusal? CheckAllowlist(EvidenceCut opened, ImmutableArray<EvidenceCut> cuts, ReplayAllowlist allowlist)
        {
            for (var index = 0; index < opened.CompletionBindings.Length; index++)
            {
                if (!ContainsBinding(allowlist.Capabilities, opened.CompletionBindings[index]))
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            for (var index = 0; index < opened.StateSourceContracts.Length; index++)
            {
                if (!ContainsSource(allowlist.StateSources, opened.StateSourceContracts[index]))
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            for (var index = 0; index < opened.RecordedPredicates.Length; index++)
            {
                if (FindPredicate(allowlist, opened.RecordedPredicates[index]) == null)
                {
                    return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                }
            }

            for (var index = 0; index < cuts.Length; index++)
            {
                switch (cuts[index])
                {
                    case EvidenceCut armed when armed.Kind == EvidenceCutKind.PredicateArmed:
                    {
                        var entry = FindPredicate(allowlist, armed.Predicate);
                        if (entry == null)
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        if (!PredicateCanonicalizer.DigestOf(entry.Definition).Equals(armed.Operands))
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.PredicateDigestMismatch);
                        }

                        break;
                    }

                    case EvidenceCut assertion when assertion.Kind == EvidenceCutKind.AssertionEvaluated:
                    {
                        var entry = FindPredicate(allowlist, assertion.Predicate);
                        if (entry == null)
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        if (!PredicateCanonicalizer.DigestOf(entry.Definition).Equals(assertion.Operands))
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.PredicateDigestMismatch);
                        }

                        break;
                    }

                    case EvidenceCut admission when admission.Kind == EvidenceCutKind.AdmissionCut:
                        if (!ContainsCapability(allowlist.Capabilities, admission.Invocation.Capability))
                        {
                            return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                        }

                        break;
                }
            }

            return null;
        }

        private static bool ContainsBinding(ImmutableArray<CompletionBinding> bindings, CompletionBinding candidate)
        {
            for (var index = 0; index < bindings.Length; index++)
            {
                if (bindings[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsCapability(ImmutableArray<CompletionBinding> bindings, CapabilityRef capability)
        {
            for (var index = 0; index < bindings.Length; index++)
            {
                if (bindings[index].Capability.Equals(capability))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsSource(ImmutableArray<StateSourceBinding> sources, StateSourceBinding candidate)
        {
            for (var index = 0; index < sources.Length; index++)
            {
                if (sources[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static PredicateAllowlistEntry? FindPredicate(ReplayAllowlist allowlist, RecordedPredicateRef reference)
        {
            for (var index = 0; index < allowlist.Predicates.Length; index++)
            {
                if (allowlist.Predicates[index].Reference.Equals(reference))
                {
                    return allowlist.Predicates[index];
                }
            }

            return null;
        }

        private static ImmutableArray<ReplayEntry> BuildEntries(ImmutableArray<EvidenceCut> cuts, out bool structuralViolation)
        {
            structuralViolation = false;
            var order = new List<RequestId>();
            var admissions = new Dictionary<RequestId, EvidenceCut>();
            var permits = new Dictionary<RequestId, EvidenceCut>();
            var terminals = new Dictionary<RequestId, EvidenceCut>();
            for (var index = 0; index < cuts.Length; index++)
            {
                switch (cuts[index])
                {
                    case EvidenceCut admission when admission.Kind == EvidenceCutKind.AdmissionCut:
                        if (admissions.ContainsKey(admission.RequestId) || !admission.ResolvedTarget.HasAuthorKey)
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        order.Add(admission.RequestId);
                        admissions.Add(admission.RequestId, admission);
                        break;
                    case EvidenceCut permit when permit.Kind == EvidenceCutKind.EffectPermit:
                        if (!admissions.ContainsKey(permit.RequestId) || permits.ContainsKey(permit.RequestId) || terminals.ContainsKey(permit.RequestId))
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        permits.Add(permit.RequestId, permit);
                        break;
                    case EvidenceCut terminal when terminal.Kind == EvidenceCutKind.TerminalCut:
                        if (!admissions.ContainsKey(terminal.RequestId) || terminals.ContainsKey(terminal.RequestId))
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        terminals.Add(terminal.RequestId, terminal);
                        break;
                }
            }

            var entries = new ReplayEntry[order.Count];
            for (var index = 0; index < order.Count; index++)
            {
                var request = order[index];
                var admission = admissions[request];
                permits.TryGetValue(request, out var permit);
                terminals.TryGetValue(request, out var terminal);

                if (terminal != null && (terminal.EffectPermitted != (permit != null) || (permit != null && terminal.Cancellation != null && terminal.Cancellation.Phase == CancellationPhase.BeforeEffect)))
                {
                    structuralViolation = true;
                    return ImmutableArray<ReplayEntry>.Empty;
                }

                var kind = ClassifyEntry(permit, terminal, out var shapeViolation);
                if (shapeViolation)
                {
                    structuralViolation = true;
                    return ImmutableArray<ReplayEntry>.Empty;
                }

                entries[index] = new ReplayEntry(request, kind, admission, permit, terminal);
            }

            return ImmutableArray.CreateRange(entries);
        }

        private static ReplayEntryKind ClassifyEntry(EvidenceCut? permit, EvidenceCut? terminal, out bool shapeViolation)
        {
            shapeViolation = false;
            if (terminal == null)
            {
                return permit == null ? ReplayEntryKind.AdmittedOnly : ReplayEntryKind.OutcomeUnknown;
            }

            if (permit != null)
            {
                return ReplayEntryKind.Completed;
            }

            if (terminal.Cancellation != null && terminal.Cancellation.Phase == CancellationPhase.BeforeEffect)
            {
                return ReplayEntryKind.PreCancelled;
            }

            if (terminal.Outcome == InteractionOutcome.Rejected)
            {
                return ReplayEntryKind.Rejected;
            }

            if (terminal.Outcome == InteractionOutcome.Faulted)
            {
                return ReplayEntryKind.PreEffectFault;
            }

            shapeViolation = true;
            return ReplayEntryKind.Rejected;
        }

        private static PlannedStop? PlanStop(ImmutableArray<EvidenceCut> cuts, ArtifactClassification classification, ImmutableArray<ReplayEntry> entries, ISecretReferenceResolver? secretResolver)
        {
            var candidates = new List<PlannedStop>();

            // 停止の形の正本は共有された静的な危険スキャンにする。事前スキャンはそれを停止の計画へ翻訳するだけにする
            for (var index = 0; index < classification.ReplayHazards.Length; index++)
            {
                var hazard = classification.ReplayHazards[index];
                candidates.Add(new PlannedStop(hazard.Position, StopKindOf(hazard), hazard.Reason));
            }

            var barrier = FirstBarrier(cuts);
            if (barrier != null)
            {
                var position = FirstComparedAtOrBeyond(cuts, barrier.FirstObservedCut);
                if (position != null)
                {
                    candidates.Add(new PlannedStop(position.Value, ReplayStopKind.Contamination, OutcomeReason.Contamination));
                }
            }

            for (var index = 0; index < cuts.Length; index++)
            {
                if (cuts[index] is EvidenceCut assertion && assertion.Kind == EvidenceCutKind.AssertionEvaluated && assertion.PredicateOutcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    candidates.Add(new PlannedStop(assertion.Sequence, ReplayStopKind.RecordedUnevaluable, assertion.PredicateOutcome.Reason));
                }
            }

            for (var index = 0; index < entries.Length; index++)
            {
                if (entries[index].Kind == ReplayEntryKind.PreEffectFault)
                {
                    candidates.Add(new PlannedStop(entries[index].Admission.Sequence, ReplayStopKind.PreEffectFault, incomparability: null));
                }
            }

            for (var index = 0; index < entries.Length; index++)
            {
                var arguments = entries[index].Admission.Arguments.Fields;
                for (var field = 0; field < arguments.Length; field++)
                {
                    if (!arguments[field].IsSecret)
                    {
                        continue;
                    }

                    if (secretResolver == null || !secretResolver.CanResolve(arguments[field].Secret))
                    {
                        candidates.Add(new PlannedStop(entries[index].Admission.Sequence, ReplayStopKind.SecretUnresolvable, incomparability: null));
                        break;
                    }
                }
            }

            if (candidates.Count == 0)
            {
                return null;
            }

            var earliest = candidates[0];
            for (var index = 1; index < candidates.Count; index++)
            {
                var candidate = candidates[index];
                if (candidate.Position < earliest.Position || (candidate.Position.Equals(earliest.Position) && candidate.Kind < earliest.Kind))
                {
                    earliest = candidate;
                }
            }

            return earliest;
        }

        private static ReplayStopKind StopKindOf(StaticReplayHazard hazard) =>
            hazard.Kind switch
            {
                StaticReplayHazardKind.OutcomeUnknownShape => ReplayStopKind.OutcomeUnknown,
                StaticReplayHazardKind.ContaminatedEffect => ReplayStopKind.Contamination,
                StaticReplayHazardKind.DuringEffectCancellation => ReplayStopKind.CancellationTiming,
                StaticReplayHazardKind.CancelledAfterEffectTerminal => ReplayStopKind.CancellationTiming,
                StaticReplayHazardKind.PredicateResolutionNotSatisfied => hazard.Reason.HasValue && hazard.Reason.Value.Equals(OutcomeReason.PredicateFault) ? ReplayStopKind.PredicateFault : ReplayStopKind.WaitTiming,

                // 閉じる側に倒す。このスキャナーが知らない危険の種類を、静かに軽い停止へ格下げしないため
                _ => throw new InvalidOperationException("Unknown static replay hazard kind: " + hazard.Kind),
            };

        private static EvidenceCut? FirstBarrier(ImmutableArray<EvidenceCut> cuts)
        {
            for (var index = 0; index < cuts.Length; index++)
            {
                if (cuts[index] is EvidenceCut barrier && barrier.Kind == EvidenceCutKind.ExternalMutationBarrier)
                {
                    return barrier;
                }
            }

            return null;
        }

        private static EvidenceSequence? FirstComparedAtOrBeyond(ImmutableArray<EvidenceCut> cuts, EvidenceSequence boundary)
        {
            for (var index = 0; index < cuts.Length; index++)
            {
                if (cuts[index].Sequence < boundary)
                {
                    continue;
                }

                if (cuts[index].Kind == EvidenceCutKind.ExternalMutationBarrier)
                {
                    continue;
                }

                return cuts[index].Sequence;
            }

            return null;
        }
    }
}
