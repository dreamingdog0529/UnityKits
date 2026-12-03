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
    public sealed class ReplayDriver
    {
        private readonly DeterministicStateCodec _codec;
        private readonly SemanticComparator _comparator;
        private bool _executed;

        public ReplayDriver(DeterministicStateCodec codec, ComparisonVocabulary vocabulary)
        {
            this._codec = codec ?? throw new ArgumentNullException(nameof(codec));
            _comparator = new SemanticComparator(vocabulary ?? throw new ArgumentNullException(nameof(vocabulary)));
        }

        public ReplayReport Execute(ReplayPlan plan, ReplayAllowlist allowlist, IReplayEnvironmentFactory factory, ISecretReferenceResolver? secretResolver, byte[] redactionKey, ReplayMode mode)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (allowlist == null)
            {
                throw new ArgumentNullException(nameof(allowlist));
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            if (redactionKey == null)
            {
                throw new ArgumentNullException(nameof(redactionKey));
            }

            if (_executed)
            {
                throw new InvalidOperationException("A replay driver executes exactly once.");
            }

            _executed = true;

            var capture = new ReplayCaptureCoordinator(plan.Profile.RecordView, plan.Profile.Scope);
            using var environment = factory.Create(plan.Opened, capture);
            var run = new Run(this, plan, allowlist, environment, capture, secretResolver, redactionKey, mode);
            return run.Execute();
        }

        private sealed class Run
        {
            private readonly ReplayDriver _driver;
            private readonly ReplayPlan _plan;
            private readonly ReplayAllowlist _allowlist;
            private readonly IReplayEnvironment _environment;
            private readonly KernelRuntime _runtime;
            private readonly ReplayCaptureCoordinator _capture;
            private readonly ISecretReferenceResolver? _secrets;
            private readonly byte[] _redactionKey;
            private readonly ReplayMode _mode;
            private readonly Dictionary<RequestId, ReplayEntry> _entriesByRequest = new Dictionary<RequestId, ReplayEntry>();
            private readonly Dictionary<RequestId, SubmissionProbe> _probes = new Dictionary<RequestId, SubmissionProbe>();

            private readonly Dictionary<RequestId, RequestId> _requestMap = new Dictionary<RequestId, RequestId>();

            internal Run(ReplayDriver driver, ReplayPlan plan, ReplayAllowlist allowlist, IReplayEnvironment environment, ReplayCaptureCoordinator capture, ISecretReferenceResolver? secrets, byte[] redactionKey, ReplayMode mode)
            {
                this._driver = driver;
                this._plan = plan;
                this._allowlist = allowlist;
                this._environment = environment;
                _runtime = environment.Runtime;
                this._capture = capture;
                this._secrets = secrets;
                this._redactionKey = redactionKey;
                this._mode = mode;
                for (var index = 0; index < plan.Entries.Length; index++)
                {
                    _entriesByRequest[plan.Entries[index].Request] = plan.Entries[index];
                }
            }

            internal ReplayReport Execute()
            {
                var cuts = _plan.Reading.Cuts;
                for (var index = 0; index < cuts.Length; index++)
                {
                    var cut = cuts[index];
                    if (_plan.Stop != null && !(cut.Sequence < _plan.Stop.Position))
                    {
                        return ReplayReport.StoppedByPlan(_plan.Stop);
                    }

                    var report = cut switch
                    {
                        EvidenceCut opened when opened.Kind == EvidenceCutKind.RecordingOpened => CompareBase(opened),
                        EvidenceCut admission when admission.Kind == EvidenceCutKind.AdmissionCut => ReplayAdmission(admission),
                        EvidenceCut permit when permit.Kind == EvidenceCutKind.EffectPermit => ComparePermit(permit),
                        EvidenceCut terminal when terminal.Kind == EvidenceCutKind.TerminalCut => CompareTerminal(terminal),
                        EvidenceCut armedSkip when armedSkip.Kind == EvidenceCutKind.PredicateArmed => null,
                        EvidenceCut resolved when resolved.Kind == EvidenceCutKind.PredicateResolved => ReevaluateWait(resolved),
                        EvidenceCut assertion when assertion.Kind == EvidenceCutKind.AssertionEvaluated => ReevaluateAssertion(assertion),
                        EvidenceCut closed when closed.Kind == EvidenceCutKind.RecordingClosed => CompareFinal(closed),
                        _ => null,
                    };
                    if (report != null)
                    {
                        return report;
                    }
                }

                return ReplayReport.AllEqual();
            }

            private ReplayReport? CompareBase(EvidenceCut opened)
            {
                var recorded = DecodeBlob(opened.BaseSnapshot, default);
                var twin = MaterializeTwinView();
                return CompareStates(opened.Sequence, "BaseState", recorded, opened.BaseSnapshot, twin);
            }

            private ReplayReport? CompareFinal(EvidenceCut closed)
            {
                var recorded = DecodeBlob(closed.FinalCheckpoint, default);
                var twin = MaterializeTwinView();
                return CompareStates(closed.Sequence, "FinalState", recorded, closed.FinalCheckpoint, twin);
            }

            private ReplayReport? ReplayAdmission(EvidenceCut admission)
            {
                var entry = _entriesByRequest[admission.RequestId];
                if (admission.Envelope.Causality.Kind == CausalityKind.Continuation)
                {
                    return AwaitContinuationAdmission(admission);
                }

                var payloadFailure = TryBuildPayload(admission, out var payload);
                if (payloadFailure != null)
                {
                    return ReplayReport.Diverged(admission.Sequence, payloadFailure, null);
                }

                _requestMap[admission.RequestId] = admission.RequestId;
                var probe = new SubmissionProbe();
                _probes[admission.RequestId] = probe;
                _runtime.Ingress.Submit(new IntentSubmission(admission.RequestId, admission.Invocation.Capability, TargetReference.ForKey(admission.ResolvedTarget.AuthorKey!.Value), payload, admission.Envelope, probe));

                if (entry.Kind == ReplayEntryKind.PreCancelled)
                {
                    _environment.AdvanceAdmissionOnly();
                    _runtime.Control.RequestCancel(admission.RequestId);
                }

                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    AdvanceUntil(() => probe.Answered || HasTerminal(admission.RequestId));

                    if (_capture.TryGet(admission.RequestId, out var rejectedCapture) && rejectedCapture.Admission != null && !rejectedCapture.Admission.Fingerprint.Equals(admission.Fingerprint))
                    {
                        return ReplayReport.Diverged(admission.Sequence, "AdmissionFingerprint", null);
                    }

                    return null;
                }

                AdvanceUntilAdmitted(() => probe.Answered || (_capture.TryGet(admission.RequestId, out var captured) && captured.Admission != null));
                if (probe.RejectionReason != null)
                {
                    return ReplayReport.Diverged(admission.Sequence, "AdmissionRefused", ReasonDiff("entries/" + admission.RequestId.Value, "accepted", probe.RejectionReason.Value.Value));
                }

                _capture.TryGet(admission.RequestId, out var entry2);
                if (!entry2.Admission!.Fingerprint.Equals(admission.Fingerprint))
                {
                    return ReplayReport.Diverged(admission.Sequence, "AdmissionFingerprint", null);
                }

                return null;
            }

            private ReplayReport? AwaitContinuationAdmission(EvidenceCut admission)
            {
                var link = admission.Envelope.Causality.Continuation!.Value;
                AdvanceUntil(() => FindContinuation(link) != null);
                var captured = FindContinuation(link)!;
                if (!captured.Fingerprint.Equals(admission.Fingerprint))
                {
                    return ReplayReport.Diverged(admission.Sequence, "ContinuationFingerprint", null);
                }

                // (親, 序数)で結ぶ。idでは結ばない。双子の子のidは双子自身のもので、あとのカットは対応表を通して解決するため
                _requestMap[admission.RequestId] = captured.Request;
                return null;
            }

            private AdmissionEvidence? FindContinuation(ContinuationLink link)
            {
                for (var index = 0; index < _capture.AdmissionOrder.Count; index++)
                {
                    if (_capture.TryGet(_capture.AdmissionOrder[index], out var captured) && captured.Admission != null && captured.Admission.Envelope.Causality.Kind == CausalityKind.Continuation && captured.Admission.Envelope.Causality.Continuation!.Value.Equals(link))
                    {
                        return captured.Admission;
                    }
                }

                return null;
            }

            private string? TryBuildPayload(EvidenceCut admission, out InvocationPayload payload)
            {
                var fields = new NamedField[admission.Arguments.Fields.Length];
                for (var index = 0; index < admission.Arguments.Fields.Length; index++)
                {
                    var argument = admission.Arguments.Fields[index];
                    if (argument.IsSecret)
                    {
                        if (_secrets == null || !_secrets.TryResolve(argument.Secret, argument.SecretValueDigest, out var resolved))
                        {
                            payload = InvocationPayload.Empty;
                            return "SecretUnresolvable";
                        }

                        if (!InvocationCanonicalizer.SensitiveValueDigest(_redactionKey, resolved).Equals(argument.SecretValueDigest))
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

            private ReplayReport? ComparePermit(EvidenceCut permit)
            {
                var twinId = MapId(permit.RequestId);
                AdvanceUntil(() => _capture.TryGet(twinId, out var captured) && (captured.Before != null || captured.MaterializationFailed));
                _capture.TryGet(twinId, out var entry);
                if (entry.Before == null)
                {
                    throw new InvalidOperationException("The twin's before view did not materialize.");
                }

                var recorded = DecodeBlob(permit.BeforeView, permit.Watermark);
                return CompareStates(permit.Sequence, "BeforeState", recorded, permit.BeforeView, entry.Before);
            }

            private RequestId MapId(RequestId recorded) => _requestMap.TryGetValue(recorded, out var twin) ? twin : recorded;

            private ReplayReport? CompareTerminal(EvidenceCut terminal)
            {
                var entry = _entriesByRequest[terminal.RequestId];
                if (entry.Kind == ReplayEntryKind.Rejected)
                {
                    return CompareRejectedTerminal(terminal);
                }

                var twinId = MapId(terminal.RequestId);
                AdvanceUntil(() => _capture.TryGet(twinId, out var captured) && captured.Terminal != null);
                _capture.TryGet(twinId, out var twin);
                var observed = twin.Terminal!;

                if (observed.Outcome != terminal.Outcome)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "TerminalOutcome", ReasonDiff("entries/" + terminal.RequestId.Value, terminal.Outcome.ToString(), observed.Outcome.ToString()));
                }

                if (observed.EffectPermitted != terminal.EffectPermitted)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "EffectPermitted", null);
                }

                if (!Nullable.Equals(observed.FaultCode, terminal.FaultCode))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "FaultCode", null);
                }

                if (!Equals(observed.Completion, terminal.CompletionEvidence))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "CompletionEvidence", null);
                }

                if (!Nullable.Equals(observed.Postcondition, terminal.Postcondition))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "Postcondition", null);
                }

                var commitments = CompareCommitments(terminal, observed);
                if (commitments != null)
                {
                    return commitments;
                }

                if (terminal.Outcome == InteractionOutcome.Cancelled && observed.Cancellation?.Phase != terminal.Cancellation!.Phase)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "CancellationPhase", null);
                }

                if (twin.MaterializationFailed && twin.After == null)
                {
                    throw new InvalidOperationException("The twin's after view did not materialize.");
                }

                var after = twin.After;
                if (after == null)
                {
                    after = MaterializeTwinView();
                }

                var recorded = DecodeBlob(terminal.AfterView, default);
                return CompareStates(terminal.Sequence, "AfterState", recorded, terminal.AfterView, after);
            }

            private ReplayReport? CompareRejectedTerminal(EvidenceCut terminal)
            {
                _probes.TryGetValue(terminal.RequestId, out var probe);
                _capture.TryGet(MapId(terminal.RequestId), out var twin);
                var observedReason = twin?.Terminal?.RejectionReason ?? probe?.RejectionReason;
                if (observedReason == null)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "TerminalOutcome", ReasonDiff("entries/" + terminal.RequestId.Value, "Rejected", "accepted"));
                }

                if (!observedReason.Value.Equals(terminal.RejectionReason!.Value))
                {
                    return ReplayReport.Diverged(terminal.Sequence, "RejectionReason", ReasonDiff("entries/" + terminal.RequestId.Value, terminal.RejectionReason.Value.Value, observedReason.Value.Value));
                }

                _capture.TryGet(terminal.RequestId, out var captured);
                if (captured?.Before != null)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "RejectedWithEffect", null);
                }

                var recorded = DecodeBlob(terminal.AfterView, default);
                return CompareStates(terminal.Sequence, "AfterState", recorded, terminal.AfterView, MaterializeTwinView());
            }

            private ReplayReport? CompareCommitments(EvidenceCut terminal, TerminalEvidence observed)
            {
                if (observed.Commitments.Length != terminal.Continuations.Length)
                {
                    return ReplayReport.Diverged(terminal.Sequence, "Commitments", null);
                }

                for (var index = 0; index < terminal.Continuations.Length; index++)
                {
                    if (!observed.Commitments[index].Equals(terminal.Continuations[index]))
                    {
                        return ReplayReport.Diverged(terminal.Sequence, "Commitments", null);
                    }
                }

                return null;
            }

            private ReplayReport? ReevaluateWait(EvidenceCut resolved)
            {
                var definition = DefinitionFor(resolved.OperationId);
                var result = DeterministicPredicateEvaluator.Evaluate(definition, new MaterializationLookup(MaterializeTwinView().Materialization), PredicateStructuralBounds.Default);
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    return ReplayReport.Incomparable(resolved.Sequence, result.Outcome.Reason);
                }

                if (result.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    return ReplayReport.Diverged(resolved.Sequence, "WaitNotSatisfied", null);
                }

                return null;
            }

            private ReplayReport? ReevaluateAssertion(EvidenceCut assertion)
            {
                var definition = PredicateDefinitionFor(assertion.Predicate);
                var result = DeterministicPredicateEvaluator.Evaluate(definition, new MaterializationLookup(MaterializeTwinView().Materialization), PredicateStructuralBounds.Default);
                if (result.Outcome.Kind == PredicateEvaluationKind.Unevaluable)
                {
                    return ReplayReport.Incomparable(assertion.Sequence, result.Outcome.Reason);
                }

                if (result.Outcome.Kind != assertion.PredicateOutcome.Kind)
                {
                    return ReplayReport.Diverged(assertion.Sequence, "AssertionOutcome", ReasonDiff("assertions/" + assertion.Predicate.Id.Value, assertion.PredicateOutcome.ToString(), result.Outcome.ToString()));
                }

                return null;
            }

            private PredicateDefinition DefinitionFor(OperationId operation)
            {
                for (var index = 0; index < _plan.Reading.Cuts.Length; index++)
                {
                    if (_plan.Reading.Cuts[index] is EvidenceCut armed && armed.Kind == EvidenceCutKind.PredicateArmed && armed.OperationId.Equals(operation))
                    {
                        return PredicateDefinitionFor(armed.Predicate);
                    }
                }

                throw new InvalidOperationException("A resolved wait without its armed cut survived the pre-scan.");
            }

            private PredicateDefinition PredicateDefinitionFor(RecordedPredicateRef reference)
            {
                for (var index = 0; index < _allowlist.Predicates.Length; index++)
                {
                    if (_allowlist.Predicates[index].Reference.Equals(reference))
                    {
                        return _allowlist.Predicates[index].Definition;
                    }
                }

                throw new InvalidOperationException("A predicate outside the allowlist survived the pre-scan.");
            }

            private ReplayReport? CompareStates(EvidenceSequence position, string site, ObservationMaterialization recorded, ContentId recordedId, RecordMaterialization twin)
            {
                if (_mode == ReplayMode.ExactArtifact)
                {
                    if (recordedId.Equals(twin.Canonical.Id))
                    {
                        return null;
                    }

                    var explanation = _driver._comparator.CompareState(recorded, twin.Materialization, _plan.Profile);
                    return ReplayReport.Diverged(position, "CanonicalMismatch", explanation.Outcome.Kind == ReplayComparisonKind.Diverged ? explanation.Diff : null);
                }

                // StrictSemanticではハッシュの近道をしない。正規のidがたまたま一致しても適格性のゲートが動かないといけず、近道は最適化であって違う意味論にはならないため
                var typed = _driver._comparator.CompareState(recorded, twin.Materialization, _plan.Profile);
                switch (typed.Outcome.Kind)
                {
                    case ReplayComparisonKind.Incomparable:
                        return ReplayReport.Incomparable(position, typed.Outcome.Reason);
                    case ReplayComparisonKind.Diverged:
                        return ReplayReport.Diverged(position, site, typed.Diff);
                    default:
                        return null;
                }
            }

            private ObservationMaterialization DecodeBlob(ContentId id, SourceRevision revision)
            {
                if (!_plan.Reading.TryGetBlob(id, out var payload))
                {
                    throw new InvalidOperationException("A referenced blob survived the pre-scan unresolved.");
                }

                return _driver._codec.Decode(payload, _plan.Opened.Incarnation, revision);
            }

            private RecordMaterialization MaterializeTwinView()
            {
                if (!_runtime.RecordObservation.TryMaterializeView(_plan.Profile.RecordView, _plan.Profile.Scope, null, out var materialization, out _))
                {
                    throw new InvalidOperationException("The twin's record view did not materialize.");
                }

                return materialization!;
            }

            private bool HasTerminal(RequestId request) => _capture.TryGet(MapId(request), out var captured) && captured.Terminal != null;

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

                        System.Threading.Thread.Sleep(1);
                    }
                }

                if (!condition())
                {
                    throw new InvalidOperationException("The twin stalled: the expected evidence never arrived.");
                }
            }

            private static SemanticDiff ReasonDiff(string path, string recorded, string actual) => new SemanticDiff(ImmutableArray.CreateRange(new[] { new SemanticDiffEntry(path, "ValueMismatch", recorded, actual) }));

            private sealed class SubmissionProbe : ISubmissionObserver
            {
                internal bool Answered { get; private set; }

                internal OutcomeReason? RejectionReason { get; private set; }

                public void OnAccepted(RequestId request) => Answered = true;

                public void OnRejected(RequestId request, OutcomeReason reason)
                {
                    Answered = true;
                    RejectionReason = reason;
                }
            }
        }
    }
}
