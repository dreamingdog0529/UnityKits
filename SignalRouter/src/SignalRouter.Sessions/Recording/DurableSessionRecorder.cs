using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Sessions.Comparison;

namespace UnityKits.SignalRouter.Sessions.Recording
{
    public sealed class DurableSessionRecorder : IRecordingSessionRecorder, IDisposable
    {
        private readonly ISessionStore _store;
        private readonly RecordingOptions _options;
        private IRecordingController? _recordingController;

        private SessionWriter? _writer;
        private bool _recordingActive;
        private OperationId _recording;
        private string _recordViewId = string.Empty;
        private string _recordViewVersion = string.Empty;
        private string _instanceId = string.Empty;
        private string _scope = string.Empty;
        private long _nextSequence;
        private int _checkpointCount;
        private readonly HashSet<Digest> _reachableSet = new HashSet<Digest>();
        private readonly List<Digest> _reachableOrder = new List<Digest>();
        private readonly Dictionary<(OperationId Parent, int Ordinal), Digest> _unresolvedContinuations = new Dictionary<(OperationId, int), Digest>();
        private int _openStep;
        private OperationId? _pendingDispatchOperation;
        private RecordedObservation? _pendingDispatchBefore;
        private Digest _pendingDispatchDigest;
        private bool _pendingDispatchReused;
        private bool _pendingDispatchLeased;
        private long _pendingDispatchWatermark;
        private long _pendingDispatchBarrierEpoch;

        private long _barrierEpoch;

        private byte[]? _deltaBaseBytes;
        private Digest _deltaBaseDigest;
        private readonly Dictionary<Digest, int> _blobDepths = new Dictionary<Digest, int>();

        private Digest _lastDispatchBlobDigest;
        private long? _lastDispatchBlobBasis;

        private long _timelineWrittenBytes;
        private long _droppedTimelineEvents;
        private bool _closeGapWritten;
        private OperationId _lastPollOperation;
        private long _lastPollRevision;

        public DurableSessionRecorder(ISessionStore store, RecordingOptions? options = null)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _options = options ?? new RecordingOptions();
        }

        public OutcomeReason? CloseRequested { get; private set; }

        public RecordingAdmissionPolicy AdmissionPolicy => RecordingAdmissionPolicy.RefuseUnkeyedTargets;

        public void Bind(IRecordingController recording)
        {
            if (_recordingController != null)
            {
                throw new KernelFaultException("Bind is valid exactly once.");
            }

            _recordingController = recording ?? throw new ArgumentNullException(nameof(recording));
        }

        public EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence)
        {
            if (_recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            if (
                !string.Equals(evidence.ProfileId, _options.Profile.ProfileId, StringComparison.Ordinal)
                || !string.Equals(evidence.ProfileVersion, _options.Profile.Version, StringComparison.Ordinal)
                || !string.Equals(evidence.RecordViewId, _options.Profile.RecordViewId, StringComparison.Ordinal)
                || !string.Equals(evidence.RecordViewVersion, _options.Profile.RecordViewVersion, StringComparison.Ordinal)
                || !string.Equals(evidence.Scope, _options.Profile.Scope, StringComparison.Ordinal)
                || !string.Equals(evidence.RedactionPolicyId, _options.Profile.RedactionPolicyId, StringComparison.Ordinal)
            )
            {
                return EvidenceReadiness.Fault;
            }

            if (_openStep == 0)
            {
                var created = _store.Create(evidence.Recording.Value);
                if (!created.IsDurable && !_options.AllowNonDurableStore)
                {
                    created.Dispose();
                    return EvidenceReadiness.Fault;
                }

                _writer = new SessionWriter(created);
                _openStep = 1;
            }

            if (_openStep == 1)
            {
                switch (_writer!.WriteHeader(evidence.Recording.Value, evidence.InstanceId))
                {
                    case WriteAnswer.Fault:
                        return FailOpen();
                    case WriteAnswer.InFlight:
                        return EvidenceReadiness.Pending;
                }

                _openStep = 2;
            }

            if (_openStep == 2)
            {
                switch (_writer!.AppendProfile(_options.Profile))
                {
                    case WriteAnswer.Fault:
                        return FailOpen();
                    case WriteAnswer.InFlight:
                        return EvidenceReadiness.Pending;
                }

                _openStep = 3;
            }

            if (_openStep == 3)
            {
                var answer = AppendBlobBounded(evidence.BaseSnapshot.Snapshot.ContentDigest, evidence.BaseSnapshot);
                if (answer != EvidenceReadiness.Ready)
                {
                    return answer == EvidenceReadiness.Fault ? FailOpen() : answer;
                }

                _lastDispatchBlobDigest = evidence.BaseSnapshot.Snapshot.ContentDigest;
                _lastDispatchBlobBasis = evidence.BaseSnapshot.Snapshot.Basis.Revision;
                _openStep = 4;
            }

            var opened = EvidenceCheckpoint.RecordingOpened(
                _nextSequence,
                evidence.ProfileId,
                evidence.ProfileVersion,
                evidence.RecordViewId,
                evidence.RecordViewVersion,
                evidence.RedactionPolicyId,
                evidence.Catalog.CompletionBindings,
                evidence.Catalog.StateSourceContracts,
                evidence.Catalog.RecordedPredicates,
                evidence.InstanceId,
                evidence.BaseSnapshot.Snapshot.ContentDigest
            );
            switch (AppendCheckpoint(opened))
            {
                case EvidenceReadiness.Fault:
                    return FailOpen();
                case EvidenceReadiness.Pending:
                    return EvidenceReadiness.Pending;
            }

            _recordingController!.ReleaseLease(evidence.BaseSnapshot.Snapshot.ContentDigest, evidence.Recording);
            _recording = evidence.Recording;
            _recordViewId = evidence.RecordViewId;
            _recordViewVersion = evidence.RecordViewVersion;
            _scope = evidence.Scope;
            _instanceId = evidence.InstanceId;
            _recordingActive = true;
            _openStep = 0;
            return EvidenceReadiness.Ready;
        }

        public void Dispose()
        {
            _writer?.Dispose();
            _writer = null;
        }

        private EvidenceReadiness FailOpen()
        {
            _writer?.Dispose();
            _writer = null;
            _openStep = 0;
            ResetPerSessionState();
            CloseRequested = null;
            return EvidenceReadiness.Fault;
        }

        public EvidenceReadiness PrepareAdmission(AdmissionEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var checkpoint = EvidenceCheckpoint.Admitted(_nextSequence, evidence.OperationId, evidence.LogicalOrder, evidence.SemanticDigest, evidence.Invocation, evidence.Arguments, evidence.ResolvedTarget, evidence.Context);
            var answer = AppendCheckpoint(checkpoint);
            if (answer == EvidenceReadiness.Ready && evidence.Context.Causality.Kind == CausalityKind.Continuation)
            {
                var link = evidence.Context.Causality.Continuation!.Value;
                _unresolvedContinuations.Remove((link.ParentOperationId, link.ContinuationOrdinal));
            }

            return answer;
        }

        public EvidenceReadiness PrepareDispatch(DispatchEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            if (_pendingDispatchOperation.HasValue && _pendingDispatchOperation.Value.Equals(evidence.OperationId) && (_pendingDispatchWatermark != evidence.Watermark || _pendingDispatchBarrierEpoch != _barrierEpoch))
            {
                ReleasePendingDispatchLease(_pendingDispatchDigest);
                ClearPendingDispatch();
            }

            if (!_pendingDispatchOperation.HasValue || !_pendingDispatchOperation.Value.Equals(evidence.OperationId))
            {
                if (_lastDispatchBlobBasis.HasValue && _lastDispatchBlobBasis.Value == evidence.Watermark && _recordingController!.RecordViewIsRevisionPure && _writer!.ContainsBlob(_lastDispatchBlobDigest))
                {
                    _pendingDispatchOperation = evidence.OperationId;
                    _pendingDispatchBefore = null;
                    _pendingDispatchDigest = _lastDispatchBlobDigest;
                    _pendingDispatchReused = true;
                    _pendingDispatchLeased = false;
                    _pendingDispatchWatermark = evidence.Watermark;
                    _pendingDispatchBarrierEpoch = _barrierEpoch;
                }
                else if (_recordingController!.TryCaptureView(_recordViewId, _recordViewVersion, _scope, evidence.Watermark, out var before, out _))
                {
                    _pendingDispatchOperation = evidence.OperationId;
                    _pendingDispatchBefore = before!;
                    _pendingDispatchDigest = before!.Snapshot.ContentDigest;
                    _pendingDispatchReused = _writer!.ContainsBlob(_pendingDispatchDigest);
                    _pendingDispatchLeased = false;
                    _pendingDispatchWatermark = evidence.Watermark;
                    _pendingDispatchBarrierEpoch = _barrierEpoch;
                }
                else
                {
                    CloseRequested ??= OutcomeReason.SinkFault;
                    return EvidenceReadiness.Fault;
                }
            }

            var beforeDigest = _pendingDispatchDigest;
            if (!_pendingDispatchReused)
            {
                if (!_pendingDispatchLeased)
                {
                    if (_recordingController!.TryLease(_pendingDispatchBefore!, _recording) != LeaseAnswer.Retained)
                    {
                        CloseRequested ??= OutcomeReason.SizeLimit;
                        ClearPendingDispatch();
                        return EvidenceReadiness.Fault;
                    }

                    _pendingDispatchLeased = true;
                }

                var blobAnswer = AppendBlobBounded(beforeDigest, _pendingDispatchBefore!);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    ReleasePendingDispatchLease(beforeDigest);
                    ClearPendingDispatch();
                    return EvidenceReadiness.Fault;
                }
            }

            var checkpoint = EvidenceCheckpoint.Dispatched(_nextSequence, evidence.OperationId, evidence.LogicalOrder, evidence.Watermark, beforeDigest, _pendingDispatchReused);
            var answer = AppendCheckpoint(checkpoint);
            if (answer == EvidenceReadiness.Pending)
            {
                return EvidenceReadiness.Pending;
            }

            if (answer == EvidenceReadiness.Ready)
            {
                _lastDispatchBlobDigest = beforeDigest;
                _lastDispatchBlobBasis = evidence.Watermark;
            }

            ReleasePendingDispatchLease(beforeDigest);
            ClearPendingDispatch();
            return answer;
        }

        private void ReleasePendingDispatchLease(Digest beforeDigest)
        {
            if (_pendingDispatchLeased)
            {
                _recordingController!.ReleaseLease(beforeDigest, _recording);
                _pendingDispatchLeased = false;
            }
        }

        private void ClearPendingDispatch()
        {
            _pendingDispatchOperation = null;
            _pendingDispatchBefore = null;
            _pendingDispatchDigest = default;
            _pendingDispatchReused = false;
            _pendingDispatchLeased = false;
            _pendingDispatchWatermark = 0;
            _pendingDispatchBarrierEpoch = 0;
        }

        public EvidenceReadiness CommitTerminal(TerminalEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            if (!_recordingController!.TryGetAfterObservation(evidence.OperationId, out var after))
            {
                CloseRequested ??= OutcomeReason.SinkFault;
                return EvidenceReadiness.Fault;
            }

            var afterDigest = after!.Snapshot.ContentDigest;
            if (!_writer!.ContainsBlob(afterDigest))
            {
                var blobAnswer = AppendBlobBounded(afterDigest, after);
                if (blobAnswer != EvidenceReadiness.Ready)
                {
                    return blobAnswer;
                }
            }

            _lastDispatchBlobDigest = afterDigest;
            _lastDispatchBlobBasis = after.Snapshot.Basis.Revision;

            var checkpoint = EvidenceCheckpoint.Terminal(_nextSequence, evidence.OperationId, evidence.LogicalOrder, evidence.Outcome, evidence.SideEffectDispatched, afterDigest, evidence.RejectionReason, evidence.FaultCode, evidence.Completion, evidence.Postcondition, evidence.Cancellation, evidence.PendingContinuations);
            var answer = AppendCheckpoint(checkpoint);
            if (answer == EvidenceReadiness.Ready)
            {
                for (var i = 0; i < evidence.PendingContinuations.Length; i++)
                {
                    _unresolvedContinuations[(evidence.OperationId, evidence.PendingContinuations[i].Ordinal)] = evidence.PendingContinuations[i].SemanticDigest;
                }
            }

            return answer;
        }

        public BarrierAnswer CommitExternalMutation(BarrierEvidence evidence)
        {
            if (!_recordingActive)
            {
                return BarrierAnswer.Continue(EvidenceReadiness.Ready);
            }

            _lastDispatchBlobBasis = null;
            _lastDispatchBlobDigest = default;
            _barrierEpoch++;

            var readiness = AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(_nextSequence, lastKnownCleanCheckpoint: _nextSequence - 1, firstObservedCheckpoint: _nextSequence, evidence.RevisionAtDetection, evidence.SourceHint, evidence.ContaminatedOperations));
            return _options.ExternalMutation == ExternalMutationPolicy.Terminate ? BarrierAnswer.RequestClose(readiness, OutcomeReason.ExternalMutation) : BarrierAnswer.Continue(readiness);
        }

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            return AppendCheckpoint(EvidenceCheckpoint.PredicateArmed(_nextSequence, evidence.Operation, evidence.Predicate, evidence.OperandsDigest, evidence.SemanticDigest, evidence.RecordViewId, evidence.RecordViewVersion, evidence.ObservationScope, evidence.Causality, evidence.ArmedViewSequence));
        }

        public EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var witnessDigest = evidence.WitnessOrFinal.Snapshot.ContentDigest;
            if (!_writer!.ContainsBlob(witnessDigest))
            {
                var blobAnswer = AppendBlobBounded(witnessDigest, evidence.WitnessOrFinal);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    _recordingController!.ReleaseLease(witnessDigest, _recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCheckpoint(EvidenceCheckpoint.PredicateResolved(_nextSequence, evidence.Operation, evidence.Outcome, witnessDigest, evidence.ResolvedViewSequence));
            if (answer != EvidenceReadiness.Pending)
            {
                _recordingController!.ReleaseLease(witnessDigest, _recording);
            }

            return answer;
        }

        public EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var snapshot = evidence.Snapshot.Snapshot;
            var snapshotDigest = snapshot.ContentDigest;
            if (!_writer!.ContainsBlob(snapshotDigest))
            {
                var blobAnswer = AppendBlobBounded(snapshotDigest, evidence.Snapshot);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    _recordingController!.ReleaseLease(snapshotDigest, _recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCheckpoint(
                EvidenceCheckpoint.AssertionEvaluated(
                    _nextSequence,
                    _instanceId,
                    snapshot.Basis.Revision,
                    evidence.ViewId,
                    evidence.ViewVersion,
                    evidence.StateSourceTableVersion,
                    evidence.Scope,
                    evidence.Domain,
                    snapshotDigest,
                    evidence.CompleteForScope,
                    evidence.Predicate,
                    evidence.OperandsDigest,
                    evidence.Clauses,
                    evidence.Outcome,
                    evidence.WitnessPaths
                )
            );
            if (answer != EvidenceReadiness.Pending)
            {
                _recordingController!.ReleaseLease(snapshotDigest, _recording);
            }

            return answer;
        }

        public EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            if (evidence.Reason.IsCompleted && _unresolvedContinuations.Count > 0)
            {
                EndRecording();
                return EvidenceReadiness.Fault;
            }

            MarkTimelineLoss();
            var finalDigest = evidence.FinalSnapshot.Snapshot.ContentDigest;
            if (!_writer!.ContainsBlob(finalDigest))
            {
                var blobAnswer = AppendBlobBounded(finalDigest, evidence.FinalSnapshot, enforceBounds: false);
                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    EndRecording();
                    return EvidenceReadiness.Fault;
                }

                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }
            }

            AddReachable(finalDigest);
            var declared = _reachableOrder.ToArray();
            var closed = EvidenceCheckpoint.RecordingClosed(_nextSequence, evidence.Reason, declaredEventCount: _checkpointCount + 1, finalDigest, ImmutableArray.CreateRange(declared));
            switch (AppendCheckpoint(closed, enforceBounds: false))
            {
                case EvidenceReadiness.Fault:
                    EndRecording();
                    return EvidenceReadiness.Fault;
                case EvidenceReadiness.Pending:
                    return EvidenceReadiness.Pending;
            }

            _recordingController!.ReleaseLease(finalDigest, evidence.Recording);
            EndRecording();
            return EvidenceReadiness.Ready;
        }

        public void NotifyTeardown()
        {
            if (!_recordingActive)
            {
                _writer?.Dispose();
                _writer = null;
                return;
            }

            MarkTimelineLoss();
            if (_recordingController!.TryCaptureView(_recordViewId, _recordViewVersion, _scope, null, out var final, out _) && final != null)
            {
                var finalDigest = final.Snapshot.ContentDigest;
                if (_writer!.ContainsBlob(finalDigest) || AppendBlobBounded(finalDigest, final, enforceBounds: false) == EvidenceReadiness.Ready)
                {
                    AddReachable(finalDigest);
                    var declared = _reachableOrder.ToArray();
                    _ = AppendCheckpoint(EvidenceCheckpoint.RecordingClosed(_nextSequence, RecordingCloseReason.Incomplete(OutcomeReason.InstanceChanged), declaredEventCount: _checkpointCount + 1, finalDigest, ImmutableArray.CreateRange(declared)), enforceBounds: false);
                }
            }

            EndRecording();
        }

        private EvidenceReadiness AppendCheckpoint(EvidenceCheckpoint checkpoint, bool enforceBounds = true)
        {
            if (enforceBounds && _checkpointCount + 1 > _options.MaxEventCount - 1)
            {
                CloseRequested ??= OutcomeReason.SizeLimit;
                return EvidenceReadiness.Fault;
            }

            switch (_writer!.AppendCheckpoint(checkpoint, enforceBounds ? EvidenceByteBudget() : long.MaxValue))
            {
                case WriteAnswer.OverBudget:
                    CloseRequested ??= OutcomeReason.SizeLimit;
                    return EvidenceReadiness.Fault;
                case WriteAnswer.Committed:
                    _nextSequence++;
                    _checkpointCount++;
                    TrackReachable(checkpoint);
                    return EvidenceReadiness.Ready;
                case WriteAnswer.InFlight:
                    return EvidenceReadiness.Pending;
                default:
                    CloseRequested ??= OutcomeReason.SinkFault;
                    return EvidenceReadiness.Fault;
            }
        }

        private EvidenceReadiness AppendBlobBounded(Digest digest, RecordedObservation observation, bool enforceBounds = true)
        {
            var payload = observation.Canonical.CopyPayload();
            if (enforceBounds && payload.Length > _options.MaxBlobBytes)
            {
                CloseRequested ??= OutcomeReason.SizeLimit;
                return EvidenceReadiness.Fault;
            }

            var budget = enforceBounds ? EvidenceByteBudget() : long.MaxValue;
            var effectiveChain = Math.Min(_options.MaxDeltaChainLength, RecordingOptions.StoreMaxChainLength);
            WriteAnswer written;
            var wroteDelta = false;
            if (enforceBounds && effectiveChain > 0 && _deltaBaseBytes != null && _blobDepths[_deltaBaseDigest] < effectiveChain && !_writer!.ContainsBlob(digest))
            {
                written = _writer.AppendBlobOrDelta(digest, payload, _deltaBaseDigest, _deltaBaseBytes, budget, out wroteDelta);
            }
            else
            {
                written = _writer!.AppendBlob(digest, payload, budget);
            }

            switch (written)
            {
                case WriteAnswer.Committed:
                    int depth;
                    if (wroteDelta)
                    {
                        depth = _blobDepths[_deltaBaseDigest] + 1;
                    }
                    else if (!_blobDepths.TryGetValue(digest, out depth))
                    {
                        depth = 0;
                    }

                    _blobDepths[digest] = depth;
                    _deltaBaseBytes = payload;
                    _deltaBaseDigest = digest;
                    return EvidenceReadiness.Ready;
                case WriteAnswer.InFlight:
                    return EvidenceReadiness.Pending;
                case WriteAnswer.OverBudget:
                    return OverBudgetAnswer();
                default:
                    return FaultWithSink();
            }
        }

        public void OfferWaitPoll(WaitPollEvidence evidence)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            if (!_recordingActive || _options.TimelineByteBudget < 1)
            {
                return;
            }

            if (evidence.Operation.Equals(_lastPollOperation) && evidence.Revision == _lastPollRevision)
            {
                return;
            }

            _lastPollOperation = evidence.Operation;
            _lastPollRevision = evidence.Revision;
            AppendTimelineRecord(TimelineRecord.WaitPoll(evidence.Operation, evidence.Predicate, evidence.Revision));
        }

        private void AppendTimelineRecord(TimelineRecord entry)
        {
            var before = _writer!.WrittenBytes;
            var budget = SaturatingAdd(before, _options.TimelineByteBudget - _timelineWrittenBytes);
            switch (_writer.AppendTimeline(entry, budget))
            {
                case WriteAnswer.Committed:
                    _timelineWrittenBytes += _writer.WrittenBytes - before;
                    break;
                case WriteAnswer.OverBudget:
                    _droppedTimelineEvents++;
                    break;
                case WriteAnswer.InFlight:
                    _droppedTimelineEvents++;
                    break;
                default:
                    _droppedTimelineEvents++;
                    CloseRequested ??= OutcomeReason.SinkFault;
                    break;
            }
        }

        private void MarkTimelineLoss()
        {
            if (!_closeGapWritten && _droppedTimelineEvents > 0 && _options.TimelineByteBudget > 0)
            {
                _closeGapWritten = true;
                _ = _writer!.AppendTimeline(TimelineRecord.Gap(_droppedTimelineEvents), long.MaxValue);
            }
        }

        private long EvidenceByteBudget() => SaturatingAdd(_options.MaxSessionBytes, _timelineWrittenBytes);

        private static long SaturatingAdd(long value, long addend) => value > long.MaxValue - addend ? long.MaxValue : value + addend;

        private EvidenceReadiness OverBudgetAnswer()
        {
            CloseRequested ??= OutcomeReason.SizeLimit;
            return EvidenceReadiness.Fault;
        }

        private EvidenceReadiness FaultWithSink()
        {
            CloseRequested ??= OutcomeReason.SinkFault;
            return EvidenceReadiness.Fault;
        }

        private void TrackReachable(EvidenceCheckpoint checkpoint)
        {
            // 到達可能性の定義はEvidenceRulesの1か所だけにする。新しいチェックポイントの種類は、書く側・読む側・閉包の検証のためにまとめて1回だけ拡張する
            foreach (var digest in EvidenceRules.ReferencedDigests(checkpoint))
            {
                AddReachable(digest);
            }
        }

        private void AddReachable(Digest digest)
        {
            if (_reachableSet.Add(digest))
            {
                _reachableOrder.Add(digest);
            }
        }

        private void EndRecording()
        {
            _writer?.Dispose();
            _writer = null;
            _recordingActive = false;
            _recording = default;
            _scope = string.Empty;
            _recordViewId = string.Empty;
            _recordViewVersion = string.Empty;
            _instanceId = string.Empty;
            _nextSequence = 0;
            _checkpointCount = 0;
            _reachableSet.Clear();
            _reachableOrder.Clear();
            ClearPendingDispatch();
            _unresolvedContinuations.Clear();
            CloseRequested = null;
            _openStep = 0;
            ResetPerSessionState();
        }

        private void ResetPerSessionState()
        {
            _deltaBaseBytes = null;
            _deltaBaseDigest = default;
            _blobDepths.Clear();
            _lastDispatchBlobDigest = default;
            _lastDispatchBlobBasis = null;
            _barrierEpoch = 0;
            _timelineWrittenBytes = 0;
            _droppedTimelineEvents = 0;
            _closeGapWritten = false;
            _lastPollOperation = default;
            _lastPollRevision = 0;
        }
    }
}
