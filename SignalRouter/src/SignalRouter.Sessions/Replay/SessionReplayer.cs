using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Replay
{
    public sealed class SessionReplayer
    {
        private readonly DeterministicStateCodec _codec;

        public SessionReplayer(DeterministicStateCodec? codec = null)
        {
            _codec = codec ?? DeterministicStateCodec.Default;
        }

        public async Task<ReplayReport> ReplayAsync(ISessionStore store, string sessionId, IReplayEnvironmentFactory environmentFactory, ReplayOptions? options = null, CancellationToken cancellationToken = default)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            ContractGrammar.ValidateIdentifier(sessionId, nameof(sessionId));
            if (environmentFactory == null)
            {
                throw new ArgumentNullException(nameof(environmentFactory));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var plan = Inspect(store, sessionId, options);
            return await ExecuteAsync(plan, environmentFactory, cancellationToken).ConfigureAwait(false);
        }

        public ReplayPlan Inspect(ISessionStore store, string sessionId, ReplayOptions? options = null)
        {
            if (store == null)
            {
                throw new ArgumentNullException(nameof(store));
            }

            ContractGrammar.ValidateIdentifier(sessionId, nameof(sessionId));
            var effectiveOptions = options ?? new ReplayOptions();
            byte[] data;
            try
            {
                data = store.ReadAll(sessionId, effectiveOptions.EffectiveReadLimits.MaxSessionBytes);
            }
            catch (InvalidOperationException)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.ResourceLimit);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.ResourceLimit), effectiveOptions);
            }

            return Inspect(data, effectiveOptions);
        }

        public ReplayPlan Inspect(byte[] sessionData, ReplayOptions? options = null)
        {
            if (sessionData == null)
            {
                throw new ArgumentNullException(nameof(sessionData));
            }

            var effectiveOptions = options ?? new ReplayOptions();
            if (effectiveOptions.Provenance != SessionProvenance.Trusted && !effectiveOptions.AcceptUntrustedSessions)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.UntrustedProvenance);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.UntrustedProvenance), effectiveOptions);
            }

            SessionReadResult reading;
            try
            {
                reading = SessionReader.Read(sessionData, effectiveOptions.EffectiveReadLimits);
            }
            catch (SessionFormatException exception)
            {
                var code = string.Equals(exception.Code, "OverBudget", StringComparison.Ordinal) ? ReplayRefusalCodes.ResourceLimit : ReplayRefusalCodes.SessionIntegrity;
                return RefusedPlan(new ReplayRefusal(code), ReplayVerificationResult.Failed(code), effectiveOptions);
            }

            if (reading.IntegrityFailure && effectiveOptions.RequireIntegrityVerification)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity), effectiveOptions);
            }

            var classification = EvidenceRules.ClassifySession(reading.Facts);
            if (classification.Outcome.Kind == RecordingOutcomeKind.OpenFailed)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.OpenFailed);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.OpenFailed, classification.Violations), effectiveOptions);
            }

            if (reading.Profile == null)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity, classification.Violations), effectiveOptions);
            }

            if (effectiveOptions.RequireIntegrityVerification)
            {
                for (var index = 0; index < classification.Violations.Length; index++)
                {
                    if (!IsHonestIncomplete(classification.Violations[index]))
                    {
                        var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                        return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity, classification.Violations), effectiveOptions);
                    }
                }

                if (classification.Closure != ClosureCheckResult.Verified && classification.Closure != ClosureCheckResult.MissingClose)
                {
                    var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                    return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity, classification.Violations), effectiveOptions);
                }
            }

            var supportedProfile = effectiveOptions.ComparisonProfile ?? reading.Profile;
            var resolution = ProfileResolver.Resolve(reading.Profile, supportedProfile, effectiveOptions.Migrations);
            if (!resolution.IsResolved)
            {
                return new ReplayPlan(
                    isExecutable: false,
                    refusal: null,
                    incomparability: resolution.IncomparableReason,
                    hazards: classification.ReplayHazards,
                    verification: ReplayVerificationResult.Failed("StrictIneligible", classification.Violations),
                    requiredSecrets: ImmutableArray<SecretReference>.Empty,
                    opened: null,
                    profile: null,
                    classification: classification,
                    entries: ImmutableArray<ReplayEntry>.Empty,
                    stop: null,
                    reading: reading,
                    options: effectiveOptions
                );
            }

            var opened = FindOpened(reading.Checkpoints);
            if (opened == null)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity, classification.Violations), effectiveOptions);
            }

            var allowlistRefusal = CheckAllowlist(opened, reading.Checkpoints, effectiveOptions);
            if (allowlistRefusal != null)
            {
                return RefusedPlan(allowlistRefusal, ReplayVerificationResult.Failed("ContractPreflight", classification.Violations), effectiveOptions);
            }

            var entries = BuildEntries(reading.Checkpoints, out var structuralViolation);
            if (structuralViolation)
            {
                var refusal = new ReplayRefusal(ReplayRefusalCodes.SessionIntegrity);
                return RefusedPlan(refusal, ReplayVerificationResult.Failed(ReplayRefusalCodes.SessionIntegrity, classification.Violations), effectiveOptions);
            }

            var requiredSecrets = CollectSecrets(entries);
            var stop = PlanStop(reading.Checkpoints, classification, entries, effectiveOptions);
            var verification = SessionVerifier.Verify(reading, classification, stop, effectiveOptions);

            return new ReplayPlan(
                isExecutable: true,
                refusal: null,
                incomparability: null,
                hazards: classification.ReplayHazards,
                verification: verification,
                requiredSecrets: requiredSecrets,
                opened: opened,
                profile: resolution.Effective!,
                classification: classification,
                entries: entries,
                stop: stop,
                reading: reading,
                options: effectiveOptions
            );
        }

        public Task<ReplayReport> ExecuteAsync(ReplayPlan plan, IReplayEnvironmentFactory environmentFactory, CancellationToken cancellationToken = default)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (environmentFactory == null)
            {
                throw new ArgumentNullException(nameof(environmentFactory));
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (!plan.IsExecutable)
            {
                if (plan.Refusal != null)
                {
                    return Task.FromResult(ReplayReport.RefusedReport(plan.Refusal, plan.Verification));
                }

                return Task.FromResult(ReplayReport.Incomparable(plan.Verification, plan.Incomparability ?? OutcomeReason.UnsupportedProfileVersion));
            }

            var comparator = new SemanticComparator(plan.Options.Normalizers);
            var capture = new ReplayCaptureRecorder(plan.Profile!.RecordViewId, plan.Profile.RecordViewVersion, plan.Profile.Scope);
            using var environment = environmentFactory.Create(plan.Opened!, capture);
            var run = new Run(_codec, comparator, plan, environment, capture, cancellationToken);
            return Task.FromResult(run.Execute());
        }

        private static ReplayPlan RefusedPlan(ReplayRefusal refusal, ReplayVerificationResult verification, ReplayOptions options) =>
            new ReplayPlan(
                isExecutable: false,
                refusal: refusal,
                incomparability: null,
                hazards: ImmutableArray<StaticReplayHazard>.Empty,
                verification: verification,
                requiredSecrets: ImmutableArray<SecretReference>.Empty,
                opened: null,
                profile: null,
                classification: null,
                entries: ImmutableArray<ReplayEntry>.Empty,
                stop: null,
                reading: null,
                options: options
            );

        private static bool IsHonestIncomplete(RuleViolation violation) =>
            string.Equals(violation.Description, "Dispatched interaction without terminal", StringComparison.Ordinal)
            || string.Equals(violation.Description, "Permitted interaction without terminal", StringComparison.Ordinal)
            || string.Equals(violation.Description, "Admitted interaction without terminal", StringComparison.Ordinal)
            || string.Equals(violation.Description, "PredicateArmed without a matching PredicateResolved", StringComparison.Ordinal);

        private static EvidenceCheckpoint? FindOpened(ImmutableArray<EvidenceCheckpoint> checkpoints)
        {
            for (var index = 0; index < checkpoints.Length; index++)
            {
                if (checkpoints[index].Kind == CheckpointKind.RecordingOpened)
                {
                    return checkpoints[index];
                }
            }

            return null;
        }

        private static ReplayRefusal? CheckAllowlist(EvidenceCheckpoint opened, ImmutableArray<EvidenceCheckpoint> checkpoints, ReplayOptions options)
        {
            if (options.AllowedCapabilities != null)
            {
                var allowed = new HashSet<CapabilityId>(options.AllowedCapabilities);
                for (var index = 0; index < opened.CompletionBindings.Length; index++)
                {
                    if (!allowed.Contains(opened.CompletionBindings[index].Capability))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }

                for (var index = 0; index < checkpoints.Length; index++)
                {
                    if (checkpoints[index].Kind == CheckpointKind.Admitted && !allowed.Contains(checkpoints[index].Invocation.Capability))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }
            }

            if (options.AllowedCompletionBindings != null)
            {
                for (var index = 0; index < opened.CompletionBindings.Length; index++)
                {
                    if (!ContainsBinding(options.AllowedCompletionBindings, opened.CompletionBindings[index]))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }

                for (var index = 0; index < checkpoints.Length; index++)
                {
                    if (checkpoints[index].Kind == CheckpointKind.Admitted && !ContainsCapability(options.AllowedCompletionBindings, checkpoints[index].Invocation.Capability))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }
            }

            if (options.AllowedStateSources != null)
            {
                for (var index = 0; index < opened.StateSourceContracts.Length; index++)
                {
                    if (!ContainsSource(options.AllowedStateSources, opened.StateSourceContracts[index]))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }
            }

            if (options.AllowedPredicates != null)
            {
                for (var index = 0; index < opened.RecordedPredicates.Length; index++)
                {
                    if (FindPredicate(options.AllowedPredicates, opened.RecordedPredicates[index]) == null)
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }
                }
            }

            for (var index = 0; index < checkpoints.Length; index++)
            {
                var checkpoint = checkpoints[index];
                if (checkpoint.Kind == CheckpointKind.PredicateArmed || checkpoint.Kind == CheckpointKind.AssertionEvaluated)
                {
                    if (options.AllowedPredicates == null)
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }

                    var entry = FindPredicate(options.AllowedPredicates, checkpoint.Predicate);
                    if (entry == null)
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.ContractAllowlist);
                    }

                    if (!PredicateCanonicalizer.DigestOf(entry.Definition).Equals(checkpoint.OperandsDigest))
                    {
                        return new ReplayRefusal(ReplayRefusalCodes.PredicateDigestMismatch);
                    }
                }
            }

            return null;
        }

        private static bool ContainsBinding(IReadOnlyList<CompletionBinding> bindings, CompletionBinding candidate)
        {
            for (var index = 0; index < bindings.Count; index++)
            {
                if (bindings[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsCapability(IReadOnlyList<CompletionBinding> bindings, CapabilityId capability)
        {
            for (var index = 0; index < bindings.Count; index++)
            {
                if (bindings[index].Capability.Equals(capability))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsSource(IReadOnlyList<StateSourceBinding> sources, StateSourceBinding candidate)
        {
            for (var index = 0; index < sources.Count; index++)
            {
                if (sources[index].Equals(candidate))
                {
                    return true;
                }
            }

            return false;
        }

        private static PredicateAllowlistEntry? FindPredicate(IReadOnlyList<PredicateAllowlistEntry> predicates, RecordedPredicateDescriptor descriptor)
        {
            for (var index = 0; index < predicates.Count; index++)
            {
                if (predicates[index].Predicate.Equals(descriptor))
                {
                    return predicates[index];
                }
            }

            return null;
        }

        private static ImmutableArray<ReplayEntry> BuildEntries(ImmutableArray<EvidenceCheckpoint> checkpoints, out bool structuralViolation)
        {
            structuralViolation = false;
            var order = new List<OperationId>();
            var admissions = new Dictionary<OperationId, EvidenceCheckpoint>();
            var dispatches = new Dictionary<OperationId, EvidenceCheckpoint>();
            var terminals = new Dictionary<OperationId, EvidenceCheckpoint>();
            for (var index = 0; index < checkpoints.Length; index++)
            {
                var checkpoint = checkpoints[index];
                switch (checkpoint.Kind)
                {
                    case CheckpointKind.Admitted:
                        if (admissions.ContainsKey(checkpoint.OperationId) || !checkpoint.ResolvedTarget.HasAuthorKey)
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        order.Add(checkpoint.OperationId);
                        admissions.Add(checkpoint.OperationId, checkpoint);
                        break;
                    case CheckpointKind.SideEffectDispatched:
                        if (!admissions.ContainsKey(checkpoint.OperationId) || dispatches.ContainsKey(checkpoint.OperationId) || terminals.ContainsKey(checkpoint.OperationId))
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        dispatches.Add(checkpoint.OperationId, checkpoint);
                        break;
                    case CheckpointKind.Terminal:
                        if (!admissions.ContainsKey(checkpoint.OperationId) || terminals.ContainsKey(checkpoint.OperationId))
                        {
                            structuralViolation = true;
                            return ImmutableArray<ReplayEntry>.Empty;
                        }

                        terminals.Add(checkpoint.OperationId, checkpoint);
                        break;
                }
            }

            var entries = new ReplayEntry[order.Count];
            for (var index = 0; index < order.Count; index++)
            {
                var opId = order[index];
                var admission = admissions[opId];
                dispatches.TryGetValue(opId, out var dispatch);
                terminals.TryGetValue(opId, out var terminal);

                if (terminal != null && (terminal.SideEffectDispatched != (dispatch != null) || (dispatch != null && terminal.Cancellation != null && terminal.Cancellation.Phase == CancellationPhase.BeforeEffect)))
                {
                    structuralViolation = true;
                    return ImmutableArray<ReplayEntry>.Empty;
                }

                var kind = ClassifyEntry(dispatch, terminal, out var shapeViolation);
                if (shapeViolation)
                {
                    structuralViolation = true;
                    return ImmutableArray<ReplayEntry>.Empty;
                }

                entries[index] = new ReplayEntry(opId, kind, admission, dispatch, terminal);
            }

            return ImmutableArray.CreateRange(entries);
        }

        private static ReplayEntryKind ClassifyEntry(EvidenceCheckpoint? dispatch, EvidenceCheckpoint? terminal, out bool shapeViolation)
        {
            shapeViolation = false;
            if (terminal == null)
            {
                return dispatch == null ? ReplayEntryKind.AdmittedOnly : ReplayEntryKind.OutcomeUnknown;
            }

            if (dispatch != null)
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

        private static ImmutableArray<SecretReference> CollectSecrets(ImmutableArray<ReplayEntry> entries)
        {
            var seen = new HashSet<SecretReference>();
            var secrets = ImmutableArray.CreateBuilder<SecretReference>();
            for (var i = 0; i < entries.Length; i++)
            {
                var fields = entries[i].Admission.Arguments.Fields;
                for (var f = 0; f < fields.Length; f++)
                {
                    if (fields[f].IsSecret && seen.Add(fields[f].Secret))
                    {
                        secrets.Add(fields[f].Secret);
                    }
                }
            }

            return secrets.ToImmutable();
        }

        private static PlannedStop? PlanStop(ImmutableArray<EvidenceCheckpoint> checkpoints, SessionClassification classification, ImmutableArray<ReplayEntry> entries, ReplayOptions options)
        {
            var candidates = new List<PlannedStop>();

            for (var index = 0; index < classification.ReplayHazards.Length; index++)
            {
                var hazard = classification.ReplayHazards[index];
                if (!options.FailOnExternalMutation && hazard.Kind == StaticReplayHazardKind.ContaminatedEffect)
                {
                    continue;
                }

                candidates.Add(new PlannedStop(StopKindOf(hazard), hazard.Position, hazard.Reason?.Value ?? hazard.Kind.ToString()));
            }

            if (options.FailOnExternalMutation)
            {
                var barrier = FirstBarrier(checkpoints);
                if (barrier != null)
                {
                    var position = FirstComparedAtOrBeyond(checkpoints, barrier.FirstObservedCheckpoint);
                    if (position.HasValue)
                    {
                        candidates.Add(new PlannedStop(ReplayStopKind.Contamination, position.Value, OutcomeReason.Contamination.Value));
                    }
                }
            }

            for (var index = 0; index < checkpoints.Length; index++)
            {
                var checkpoint = checkpoints[index];
                if (checkpoint.Kind == CheckpointKind.AssertionEvaluated && checkpoint.PredicateOutcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    candidates.Add(new PlannedStop(ReplayStopKind.RecordedUnevaluable, checkpoint.Sequence, checkpoint.PredicateOutcome.Reason.Value));
                }
            }

            for (var index = 0; index < entries.Length; index++)
            {
                if (entries[index].Kind == ReplayEntryKind.PreEffectFault)
                {
                    candidates.Add(new PlannedStop(ReplayStopKind.PreEffectFault, entries[index].Admission.Sequence, "PreEffectFault"));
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

                    if (options.SecretResolver == null || !options.SecretResolver.CanResolve(arguments[field].Secret))
                    {
                        candidates.Add(new PlannedStop(ReplayStopKind.SecretUnresolvable, entries[index].Admission.Sequence, "SecretUnresolvable"));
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
                if (candidate.Position < earliest.Position || (candidate.Position == earliest.Position && candidate.Kind < earliest.Kind))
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
                _ => throw new InvalidOperationException("Unknown static replay hazard kind: " + hazard.Kind),
            };

        private static EvidenceCheckpoint? FirstBarrier(ImmutableArray<EvidenceCheckpoint> checkpoints)
        {
            for (var index = 0; index < checkpoints.Length; index++)
            {
                if (checkpoints[index].Kind == CheckpointKind.ExternalMutationBarrier)
                {
                    return checkpoints[index];
                }
            }

            return null;
        }

        private static long? FirstComparedAtOrBeyond(ImmutableArray<EvidenceCheckpoint> checkpoints, long boundary)
        {
            for (var index = 0; index < checkpoints.Length; index++)
            {
                if (checkpoints[index].Sequence < boundary)
                {
                    continue;
                }

                if (checkpoints[index].Kind == CheckpointKind.ExternalMutationBarrier)
                {
                    continue;
                }

                return checkpoints[index].Sequence;
            }

            return null;
        }

        private static class SessionVerifier
        {
            internal static ReplayVerificationResult Verify(SessionReadResult reading, SessionClassification classification, PlannedStop? stop, ReplayOptions options)
            {
                if (classification.Outcome.Kind != RecordingOutcomeKind.Completed)
                {
                    return ReplayVerificationResult.Failed("NotCompleted", classification.Violations);
                }

                if (stop != null)
                {
                    return ReplayVerificationResult.Failed("StrictIneligible", classification.Violations);
                }

                if (options.RequiredAssertions != null)
                {
                    for (var index = 0; index < options.RequiredAssertions.Count; index++)
                    {
                        if (!IsSatisfiedAssertionAt(reading.Checkpoints, options.RequiredAssertions[index]))
                        {
                            return ReplayVerificationResult.Failed("RequiredAssertionNotSatisfied", classification.Violations);
                        }
                    }
                }

                return ReplayVerificationResult.Verified;
            }

            private static bool IsSatisfiedAssertionAt(ImmutableArray<EvidenceCheckpoint> checkpoints, long required)
            {
                for (var index = 0; index < checkpoints.Length; index++)
                {
                    if (checkpoints[index].Sequence == required)
                    {
                        return checkpoints[index].Kind == CheckpointKind.AssertionEvaluated && checkpoints[index].PredicateOutcome.Kind == PredicateEvaluationKind.Satisfied;
                    }
                }

                return false;
            }
        }

        private sealed class ReplayCaptureRecorder : ISessionRecorder
        {
            internal sealed class CapturedEntry
            {
                internal AdmissionEvidence? Admission { get; set; }

                internal RecordedObservation? Before { get; set; }

                internal TerminalEvidence? Terminal { get; set; }

                internal RecordedObservation? After { get; set; }

                internal bool ObservationFailed { get; set; }
            }

            private readonly string _viewId;
            private readonly string _viewVersion;
            private readonly string _scope;
            private readonly Dictionary<OperationId, CapturedEntry> _entries = new Dictionary<OperationId, CapturedEntry>();
            private IRecordingController? _recording;

            internal ReplayCaptureRecorder(string viewId, string viewVersion, string scope)
            {
                _viewId = viewId;
                _viewVersion = viewVersion;
                _scope = scope;
            }

            internal void Bind(IRecordingController recording) => _recording = recording;

            internal bool TryGet(OperationId operationId, out CapturedEntry entry) => _entries.TryGetValue(operationId, out entry!);

            internal IEnumerable<KeyValuePair<OperationId, CapturedEntry>> Entries => _entries;

            public EvidenceReadiness PrepareAdmission(AdmissionEvidence evidence)
            {
                GetOrCreate(evidence.OperationId).Admission = evidence;
                return EvidenceReadiness.Ready;
            }

            public EvidenceReadiness PrepareDispatch(DispatchEvidence evidence)
            {
                var entry = GetOrCreate(evidence.OperationId);
                if (_recording != null && _recording.TryCaptureView(_viewId, _viewVersion, _scope, evidence.Watermark, out var observation, out _))
                {
                    entry.Before = observation;
                }
                else
                {
                    entry.ObservationFailed = true;
                }

                return EvidenceReadiness.Ready;
            }

            public EvidenceReadiness CommitTerminal(TerminalEvidence evidence)
            {
                var entry = GetOrCreate(evidence.OperationId);
                entry.Terminal = evidence;
                if (_recording != null)
                {
                    if (_recording.TryGetAfterObservation(evidence.OperationId, out var after) && after != null && string.Equals(after.Snapshot.Basis.ViewId, _viewId, StringComparison.Ordinal) && string.Equals(after.Snapshot.Basis.ViewVersion, _viewVersion, StringComparison.Ordinal) && string.Equals(after.Snapshot.Basis.Scope, _scope, StringComparison.Ordinal))
                    {
                        entry.After = after;
                    }
                    else if (_recording.TryCaptureView(_viewId, _viewVersion, _scope, null, out var captured, out _))
                    {
                        entry.After = captured;
                    }
                    else
                    {
                        entry.ObservationFailed = true;
                    }
                }

                return EvidenceReadiness.Ready;
            }

            private CapturedEntry GetOrCreate(OperationId operationId)
            {
                if (!_entries.TryGetValue(operationId, out var entry))
                {
                    entry = new CapturedEntry();
                    _entries.Add(operationId, entry);
                }

                return entry;
            }
        }

        private sealed class Run
        {
            private readonly DeterministicStateCodec _codec;
            private readonly SemanticComparator _comparator;
            private readonly ReplayPlan _plan;
            private readonly IReplayEnvironment _environment;
            private readonly SignalRouterKernel _kernel;
            private readonly ReplayCaptureRecorder _capture;
            private readonly CancellationToken _cancellationToken;
            private readonly Dictionary<OperationId, ReplayEntry> _entriesByOperation = new Dictionary<OperationId, ReplayEntry>();
            private readonly Dictionary<OperationId, SubmissionProbe> _probes = new Dictionary<OperationId, SubmissionProbe>();
            private readonly Dictionary<OperationId, OperationId> _operationMap = new Dictionary<OperationId, OperationId>();

            internal Run(DeterministicStateCodec codec, SemanticComparator comparator, ReplayPlan plan, IReplayEnvironment environment, ReplayCaptureRecorder capture, CancellationToken cancellationToken)
            {
                _codec = codec;
                _comparator = comparator;
                _plan = plan;
                _environment = environment;
                _kernel = environment.Kernel;
                _capture = capture;
                _capture.Bind(_kernel.Recording);
                _cancellationToken = cancellationToken;
                for (var index = 0; index < plan.Entries.Length; index++)
                {
                    _entriesByOperation[plan.Entries[index].OperationId] = plan.Entries[index];
                }
            }

            internal ReplayReport Execute()
            {
                var checkpoints = _plan.Reading!.Checkpoints;
                for (var index = 0; index < checkpoints.Length; index++)
                {
                    _cancellationToken.ThrowIfCancellationRequested();
                    var checkpoint = checkpoints[index];
                    if (_plan.Stop != null && checkpoint.Sequence >= _plan.Stop.Position)
                    {
                        return ReplayReport.StoppedByPlan(_plan.Verification, _plan.Stop);
                    }

                    var report = checkpoint.Kind switch
                    {
                        CheckpointKind.RecordingOpened => CompareBase(checkpoint),
                        CheckpointKind.Admitted => ReplayAdmission(checkpoint),
                        CheckpointKind.SideEffectDispatched => CompareDispatch(checkpoint),
                        CheckpointKind.Terminal => CompareTerminal(checkpoint),
                        CheckpointKind.PredicateArmed => null,
                        CheckpointKind.PredicateResolved => ReevaluateWait(checkpoint),
                        CheckpointKind.AssertionEvaluated => ReevaluateAssertion(checkpoint),
                        CheckpointKind.RecordingClosed => CompareFinal(checkpoint),
                        _ => null,
                    };
                    if (report != null)
                    {
                        return report;
                    }
                }

                return ReplayReport.Matched(_plan.Verification);
            }

            private ReplayReport? CompareBase(EvidenceCheckpoint opened)
            {
                var recorded = DecodeBlob(opened.BaseSnapshotDigest, 0);
                var twin = CaptureTwinView();
                return CompareStates(opened.Sequence, "BaseState", recorded, opened.BaseSnapshotDigest, twin);
            }

            private ReplayReport? CompareFinal(EvidenceCheckpoint closed)
            {
                var recorded = DecodeBlob(closed.FinalCheckpointDigest, 0);
                var twin = CaptureTwinView();
                return CompareStates(closed.Sequence, "FinalState", recorded, closed.FinalCheckpointDigest, twin);
            }

            private ReplayReport? ReplayAdmission(EvidenceCheckpoint admission)
            {
                var entry = _entriesByOperation[admission.OperationId];
                if (admission.Context.Causality.Kind == CausalityKind.Continuation)
                {
                    return AwaitContinuationAdmission(admission);
                }

                var payloadFailure = TryBuildPayload(admission, out var payload);
                if (payloadFailure != null)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + admission.OperationId.Value, "valid", payloadFailure), admission.Sequence);
                }

                _operationMap[admission.OperationId] = admission.OperationId;
                var probe = new SubmissionProbe();
                _probes[admission.OperationId] = probe;
                _kernel.Submit(new InvocationRequest(admission.Invocation.Capability, TargetReference.ForKey(admission.ResolvedTarget.AuthorKey!), payload, admission.Context, admission.OperationId, probe));

                if (entry.Kind == ReplayEntryKind.PreCancelled)
                {
                    _environment.AdvanceAdmissionOnly();
                    _kernel.Cancel(admission.OperationId);
                }

                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    AdvanceUntil(() => probe.Answered || HasTerminal(admission.OperationId));

                    if (_capture.TryGet(admission.OperationId, out var rejectedCapture) && rejectedCapture.Admission != null && !rejectedCapture.Admission.SemanticDigest.Equals(admission.SemanticDigest))
                    {
                        return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + admission.OperationId.Value, admission.SemanticDigest.ToString(), rejectedCapture.Admission.SemanticDigest.ToString()), admission.Sequence);
                    }

                    return null;
                }

                AdvanceUntilAdmitted(() => probe.Answered || (_capture.TryGet(admission.OperationId, out var captured) && captured.Admission != null));
                if (probe.RejectionReason != null)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + admission.OperationId.Value, "accepted", probe.RejectionReason.Value.Value), admission.Sequence);
                }

                _capture.TryGet(admission.OperationId, out var entry2);
                if (!entry2.Admission!.SemanticDigest.Equals(admission.SemanticDigest))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + admission.OperationId.Value, admission.SemanticDigest.ToString(), entry2.Admission.SemanticDigest.ToString()), admission.Sequence);
                }

                return null;
            }

            private ReplayReport? AwaitContinuationAdmission(EvidenceCheckpoint admission)
            {
                var link = admission.Context.Causality.Continuation!.Value;
                var twinParent = MapId(link.ParentOperationId);
                OperationId twinChild = default;
                AdvanceUntil(() => TryFindContinuation(twinParent, link.ContinuationOrdinal, out twinChild));
                _operationMap[admission.OperationId] = twinChild;

                _capture.TryGet(twinChild, out var captured);
                if (!captured.Admission!.SemanticDigest.Equals(admission.SemanticDigest))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + admission.OperationId.Value, admission.SemanticDigest.ToString(), captured.Admission.SemanticDigest.ToString()), admission.Sequence);
                }

                return null;
            }

            private bool TryFindContinuation(OperationId twinParent, int ordinal, out OperationId twinChild)
            {
                foreach (var pair in _capture.Entries)
                {
                    var adm = pair.Value.Admission;
                    if (adm != null && adm.Context.Causality.Kind == CausalityKind.Continuation && adm.Context.Causality.Continuation!.Value.ParentOperationId.Equals(twinParent) && adm.Context.Causality.Continuation.Value.ContinuationOrdinal == ordinal)
                    {
                        twinChild = pair.Key;
                        return true;
                    }
                }

                twinChild = default;
                return false;
            }

            private string? TryBuildPayload(EvidenceCheckpoint admission, out InvocationPayload payload)
            {
                var arguments = admission.Arguments.Fields;
                var fields = new NamedField[arguments.Length];
                for (var index = 0; index < arguments.Length; index++)
                {
                    var argument = arguments[index];
                    if (argument.IsSecret)
                    {
                        var resolver = _plan.Options.SecretResolver;
                        if (resolver == null || !resolver.TryResolve(argument.Secret, argument.SecretValueDigest, out var resolved))
                        {
                            payload = InvocationPayload.Empty;
                            return "SecretUnresolvable";
                        }

                        var actualDigest = InvocationCanonicalizer.SensitiveValueDigest(_plan.Options.EffectiveRedactionKey, resolved);
                        if (!actualDigest.Equals(argument.SecretValueDigest))
                        {
                            payload = InvocationPayload.Empty;
                            return "SecretDigestMismatch";
                        }

                        fields[index] = new NamedField(argument.Name, resolved);
                    }
                    else
                    {
                        fields[index] = new NamedField(argument.Name, argument.Value);
                    }
                }

                payload = new InvocationPayload(ImmutableArray.CreateRange(fields));
                return null;
            }

            private ReplayReport? CompareDispatch(EvidenceCheckpoint dispatch)
            {
                var twinId = MapId(dispatch.OperationId);
                AdvanceUntil(() => _capture.TryGet(twinId, out var captured) && (captured.Before != null || captured.ObservationFailed));
                _capture.TryGet(twinId, out var entry);
                if (entry.Before == null)
                {
                    throw new InvalidOperationException("The twin's before view did not materialize.");
                }

                var recorded = DecodeBlob(dispatch.BeforeViewDigest, dispatch.Watermark);
                return CompareStates(dispatch.Sequence, "BeforeState", recorded, dispatch.BeforeViewDigest, entry.Before);
            }

            private OperationId MapId(OperationId recorded) => _operationMap.TryGetValue(recorded, out var twin) ? twin : recorded;

            private ReplayReport? CompareTerminal(EvidenceCheckpoint terminal)
            {
                var entry = _entriesByOperation[terminal.OperationId];
                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    return CompareRejectedTerminal(terminal);
                }

                var twinId = MapId(terminal.OperationId);
                AdvanceUntil(() => _capture.TryGet(twinId, out var captured) && captured.Terminal != null);
                _capture.TryGet(twinId, out var twin);
                var observed = twin.Terminal!;

                if (observed.Outcome != terminal.Outcome)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value, terminal.Outcome.ToString(), observed.Outcome.ToString()), terminal.Sequence);
                }

                if (observed.SideEffectDispatched != terminal.SideEffectDispatched)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/dispatched", terminal.SideEffectDispatched.ToString(), observed.SideEffectDispatched.ToString()), terminal.Sequence);
                }

                if (!Nullable.Equals(observed.FaultCode, terminal.FaultCode))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/fault", terminal.FaultCode?.Value ?? "none", observed.FaultCode?.Value ?? "none"), terminal.Sequence);
                }

                if (!Equals(observed.Completion, terminal.CompletionEvidence))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/completion", terminal.CompletionEvidence?.ToString() ?? "none", observed.Completion?.ToString() ?? "none"), terminal.Sequence);
                }

                if (!Nullable.Equals(observed.Postcondition, terminal.Postcondition))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/postcondition", terminal.Postcondition?.ToString() ?? "none", observed.Postcondition?.ToString() ?? "none"), terminal.Sequence);
                }

                var continuations = CompareContinuations(terminal, observed);
                if (continuations != null)
                {
                    return continuations;
                }

                if (terminal.Outcome == InteractionOutcome.Cancelled && observed.Cancellation?.Phase != terminal.Cancellation!.Phase)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/cancellation", terminal.Cancellation!.Phase.ToString(), observed.Cancellation?.Phase.ToString() ?? "none"), terminal.Sequence);
                }

                if (twin.ObservationFailed && twin.After == null)
                {
                    throw new InvalidOperationException("The twin's after view did not materialize.");
                }

                var after = twin.After ?? CaptureTwinView();
                var recorded = DecodeBlob(terminal.AfterViewDigest, 0);
                return CompareStates(terminal.Sequence, "AfterState", recorded, terminal.AfterViewDigest, after);
            }

            private ReplayReport? CompareRejectedTerminal(EvidenceCheckpoint terminal)
            {
                _probes.TryGetValue(terminal.OperationId, out var probe);
                _capture.TryGet(MapId(terminal.OperationId), out var twin);
                var observedReason = twin?.Terminal?.RejectionReason ?? probe?.RejectionReason;
                if (observedReason == null)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value, "Rejected", "accepted"), terminal.Sequence);
                }

                if (!observedReason.Value.Equals(terminal.RejectionReason!.Value))
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value, terminal.RejectionReason.Value.Value, observedReason.Value.Value), terminal.Sequence);
                }

                _capture.TryGet(terminal.OperationId, out var captured);
                if (captured?.Before != null)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value, "no-effect", "effect-dispatched"), terminal.Sequence);
                }

                var recorded = DecodeBlob(terminal.AfterViewDigest, 0);
                return CompareStates(terminal.Sequence, "AfterState", recorded, terminal.AfterViewDigest, CaptureTwinView());
            }

            private ReplayReport? CompareContinuations(EvidenceCheckpoint terminal, TerminalEvidence observed)
            {
                if (observed.PendingContinuations.Length != terminal.Continuations.Length)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/continuations", terminal.Continuations.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), observed.PendingContinuations.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)), terminal.Sequence);
                }

                for (var index = 0; index < terminal.Continuations.Length; index++)
                {
                    if (!observed.PendingContinuations[index].Equals(terminal.Continuations[index]))
                    {
                        return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("entries/" + terminal.OperationId.Value + "/continuations/" + index, terminal.Continuations[index].SemanticDigest.ToString(), observed.PendingContinuations[index].SemanticDigest.ToString()), terminal.Sequence);
                    }
                }

                return null;
            }

            private ReplayReport? ReevaluateWait(EvidenceCheckpoint resolved)
            {
                var definition = DefinitionFor(resolved.OperationId);
                var result = DeterministicPredicateEvaluator.Evaluate(definition, new ObservationSnapshotLookup(CaptureTwinView().Snapshot), PredicateStructuralBounds.Default);
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    return ReplayReport.Incomparable(_plan.Verification, result.Outcome.Reason, stoppedAt: resolved.Sequence);
                }

                if (result.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("waits/" + resolved.OperationId.Value, "Satisfied", result.Outcome.ToString()), resolved.Sequence);
                }

                return null;
            }

            private ReplayReport? ReevaluateAssertion(EvidenceCheckpoint assertion)
            {
                var definition = PredicateDefinitionFor(assertion.Predicate);
                var result = DeterministicPredicateEvaluator.Evaluate(definition, new ObservationSnapshotLookup(CaptureTwinView().Snapshot), PredicateStructuralBounds.Default);
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    return ReplayReport.Incomparable(_plan.Verification, result.Outcome.Reason, stoppedAt: assertion.Sequence);
                }

                if (result.Outcome.Kind != assertion.PredicateOutcome.Kind)
                {
                    return ReplayReport.Mismatched(_plan.Verification, ReasonDiff("assertions/" + assertion.Predicate.Id, assertion.PredicateOutcome.ToString(), result.Outcome.ToString()), assertion.Sequence);
                }

                return null;
            }

            private PredicateDefinition DefinitionFor(OperationId operation)
            {
                var checkpoints = _plan.Reading!.Checkpoints;
                for (var index = 0; index < checkpoints.Length; index++)
                {
                    if (checkpoints[index].Kind == CheckpointKind.PredicateArmed && checkpoints[index].OperationId.Equals(operation))
                    {
                        return PredicateDefinitionFor(checkpoints[index].Predicate);
                    }
                }

                throw new InvalidOperationException("A resolved wait without its armed checkpoint survived inspection.");
            }

            private PredicateDefinition PredicateDefinitionFor(RecordedPredicateDescriptor descriptor)
            {
                var predicates = _plan.Options.AllowedPredicates;
                if (predicates != null)
                {
                    for (var index = 0; index < predicates.Count; index++)
                    {
                        if (predicates[index].Predicate.Equals(descriptor))
                        {
                            return predicates[index].Definition;
                        }
                    }
                }

                throw new InvalidOperationException("A predicate outside the allowlist survived inspection.");
            }

            private ReplayReport? CompareStates(long position, string site, ObservationSnapshot recorded, Digest recordedDigest, RecordedObservation twin)
            {
                if (_plan.Options.Mode == ReplayMode.ExactSession)
                {
                    if (recordedDigest.Equals(twin.Canonical.ContentDigest))
                    {
                        return null;
                    }

                    var explanation = _comparator.CompareState(recorded, twin.Snapshot, _plan.Profile!);
                    var diff = explanation.Kind == ComparisonOutcomeKind.Diverged ? explanation.Diff! : ReasonDiff(site, recordedDigest.ToString(), twin.Canonical.ContentDigest.ToString());
                    return ReplayReport.Mismatched(_plan.Verification, diff, position);
                }

                // StrictSemanticではハッシュの近道をしない。正規のダイジェストがたまたま一致しても適格性のゲートが動かないといけず、近道は最適化であって違う意味論にはならないため
                var typed = _comparator.CompareState(recorded, twin.Snapshot, _plan.Profile!);
                switch (typed.Kind)
                {
                    case ComparisonOutcomeKind.Incomparable:
                        return ReplayReport.Incomparable(_plan.Verification, typed.IncomparableReason!.Value, stoppedAt: position);
                    case ComparisonOutcomeKind.Diverged:
                        return ReplayReport.Mismatched(_plan.Verification, typed.Diff!, position);
                    default:
                        return null;
                }
            }

            private ObservationSnapshot DecodeBlob(Digest digest, long revision)
            {
                if (!_plan.Reading!.TryGetBlob(digest, out var payload))
                {
                    throw new InvalidOperationException("A referenced blob survived inspection unresolved.");
                }

                return _codec.Decode(payload, _plan.Opened!.InstanceId, revision);
            }

            private RecordedObservation CaptureTwinView()
            {
                if (!_kernel.Recording.TryCaptureView(_plan.Profile!.RecordViewId, _plan.Profile.RecordViewVersion, _plan.Profile.Scope, null, out var observation, out _))
                {
                    throw new InvalidOperationException("The twin's record view did not materialize.");
                }

                return observation!;
            }

            private bool HasTerminal(OperationId operationId) => _capture.TryGet(MapId(operationId), out var captured) && captured.Terminal != null;

            private void AdvanceUntilAdmitted(Func<bool> condition)
            {
                const int maxAdmissionSteps = 256;
                for (var step = 0; step < maxAdmissionSteps; step++)
                {
                    if (condition())
                    {
                        return;
                    }

                    _environment.AdvanceAdmissionOnly();
                }

                if (!condition())
                {
                    throw new InvalidOperationException("The twin stalled: the admission never completed.");
                }
            }

            private void AdvanceUntil(Func<bool> condition)
            {
                const int maxStepsPerWait = 65536;
                var idleGrace = 256;
                for (var step = 0; step < maxStepsPerWait; step++)
                {
                    if (condition())
                    {
                        return;
                    }

                    if (!_environment.Advance() && !condition())
                    {
                        if (--idleGrace <= 0)
                        {
                            throw new InvalidOperationException("The twin stalled: the expected evidence never arrived.");
                        }

                        Thread.Sleep(1);
                    }
                }

                if (!condition())
                {
                    throw new InvalidOperationException("The twin stalled: the expected evidence never arrived.");
                }
            }

            private static SemanticDiff ReasonDiff(string path, string recorded, string actual) => new SemanticDiff(ImmutableArray.Create(new SemanticDiffEntry(path, "ValueMismatch", recorded, actual)));

            private sealed class SubmissionProbe : ISubmissionObserver
            {
                internal bool Answered { get; private set; }

                internal OutcomeReason? RejectionReason { get; private set; }

                public void OnAccepted(OperationId operationId) => Answered = true;

                public void OnRejected(OperationId operationId, OutcomeReason reason)
                {
                    Answered = true;
                    RejectionReason = reason;
                }
            }
        }
    }
}
