using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Recording
{
    public sealed class DurableEvidenceCoordinator : IRecordingCoordinator, IDisposable
    {
        private readonly IArtifactStore _store;
        private readonly RecordingCoordinatorOptions _options;
        private IRecordObservationServices? _services;

        private ArtifactWriter? _writer;
        private bool _recordingActive;
        private OperationId _recording;
        private ViewContractRef _recordView;
        private RuntimeIncarnationId _incarnation;
        private string _scope = string.Empty;
        private ulong _nextSequence;
        private int _cutCount;
        private readonly HashSet<ContentId> _reachableSet = new HashSet<ContentId>();
        private readonly List<ContentId> _reachableOrder = new List<ContentId>();
        private readonly Dictionary<(RequestId Parent, int Ordinal), SemanticFingerprint> _unresolvedCommitments = new Dictionary<(RequestId, int), SemanticFingerprint>();
        private int _openStep;
        private RequestId? _pendingPermitRequest;
        private RecordMaterialization? _pendingPermitBefore;
        private ContentId _pendingPermitContentId;
        private bool _pendingPermitReused;
        private bool _pendingPermitLeased;
        private SourceRevision _pendingPermitWatermark;
        private long _pendingPermitBarrierEpoch;

        private long _barrierEpoch;

        private byte[]? _deltaBaseBytes;
        private ContentId _deltaBaseId;
        private readonly Dictionary<ContentId, int> _blobDepths = new Dictionary<ContentId, int>();

        private ContentId _lastPermitBlobId;
        private SourceRevision? _lastPermitBlobBasis;

        private long _timelineWrittenBytes;
        private long _droppedTimelineEvents;
        private bool _closeGapWritten;
        private OperationId _lastPollOperation;
        private SourceRevision _lastPollRevision;

        public DurableEvidenceCoordinator(IArtifactStore store, RecordingCoordinatorOptions options)
        {
            this._store = store ?? throw new ArgumentNullException(nameof(store));
            this._options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public OutcomeReason? CloseRequested { get; private set; }

        public RecordingAdmissionPolicy AdmissionPolicy => RecordingAdmissionPolicy.RefuseUnkeyedTargets;

        public void Bind(IRecordObservationServices services)
        {
            if (_services != null)
            {
                throw new KernelFaultException("Bind is valid exactly once.");
            }

            _services = services ?? throw new ArgumentNullException(nameof(services));
        }

        public EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence)
        {
            if (_recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            if (!evidence.Profile.Equals(_options.Profile.Reference) || !evidence.RecordView.Equals(_options.Profile.RecordView) || !string.Equals(evidence.Scope, _options.Profile.Scope, StringComparison.Ordinal) || !evidence.RedactionPolicy.Equals(_options.Profile.RedactionPolicy))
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

                _writer = new ArtifactWriter(created);
                _openStep = 1;
            }

            if (_openStep == 1)
            {
                switch (_writer!.WriteHeader(evidence.Recording.Value, evidence.Incarnation))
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
                var answer = AppendBlobBounded(evidence.BaseSnapshot.Snapshot.ContentId, evidence.BaseSnapshot);
                if (answer != EvidenceReadiness.Ready)
                {
                    return answer == EvidenceReadiness.Fault ? FailOpen() : answer;
                }

                _lastPermitBlobId = evidence.BaseSnapshot.Snapshot.ContentId;
                _lastPermitBlobBasis = evidence.BaseSnapshot.Snapshot.Basis.Revision;
                _openStep = 4;
            }

            var opened = EvidenceCut.RecordingOpened(new EvidenceSequence(_nextSequence), evidence.Profile, evidence.RecordView, evidence.RedactionPolicy, evidence.Catalog.CompletionBindings, evidence.Catalog.StateSourceContracts, evidence.Catalog.RecordedPredicates, evidence.Incarnation, evidence.BaseSnapshot.Snapshot.ContentId);
            switch (AppendCut(opened))
            {
                case EvidenceReadiness.Fault:
                    return FailOpen();
                case EvidenceReadiness.Pending:
                    return EvidenceReadiness.Pending;
            }

            _services!.ReleaseLease(evidence.BaseSnapshot.Snapshot.ContentId, evidence.Recording);
            _recording = evidence.Recording;
            _recordView = evidence.RecordView;
            _scope = evidence.Scope;
            _incarnation = evidence.Incarnation;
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
            ResetPerArtifactState();
            CloseRequested = null;
            return EvidenceReadiness.Fault;
        }

        public EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var cut = EvidenceCut.AdmissionCut(new EvidenceSequence(_nextSequence), evidence.Request, evidence.Order, evidence.Fingerprint, evidence.Invocation, evidence.Arguments, evidence.ResolvedTarget, evidence.Envelope);
            var answer = AppendCut(cut);
            if (answer == EvidenceReadiness.Ready && evidence.Envelope.Causality.Kind == CausalityKind.Continuation)
            {
                var link = evidence.Envelope.Causality.Continuation!.Value;
                _unresolvedCommitments.Remove((link.ParentRequestId, link.ContinuationOrdinal));
            }

            return answer;
        }

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            if (_pendingPermitRequest.HasValue && _pendingPermitRequest.Value.Equals(evidence.Request) && (!_pendingPermitWatermark.Equals(evidence.Watermark) || _pendingPermitBarrierEpoch != _barrierEpoch))
            {
                ReleasePendingPermitLease(_pendingPermitContentId);
                ClearPendingPermit();
            }

            if (!_pendingPermitRequest.HasValue || !_pendingPermitRequest.Value.Equals(evidence.Request))
            {
                if (_lastPermitBlobBasis.HasValue && _lastPermitBlobBasis.Value.Equals(evidence.Watermark) && _services!.RecordViewIsRevisionPure && _writer!.ContainsBlob(_lastPermitBlobId))
                {
                    _pendingPermitRequest = evidence.Request;
                    _pendingPermitBefore = null;
                    _pendingPermitContentId = _lastPermitBlobId;
                    _pendingPermitReused = true;
                    _pendingPermitLeased = false;
                    _pendingPermitWatermark = evidence.Watermark;
                    _pendingPermitBarrierEpoch = _barrierEpoch;
                }
                else if (_services!.TryMaterializeView(_recordView, _scope, evidence.Watermark, out var before, out _))
                {
                    _pendingPermitRequest = evidence.Request;
                    _pendingPermitBefore = before!;
                    _pendingPermitContentId = before!.Snapshot.ContentId;
                    _pendingPermitReused = _writer!.ContainsBlob(_pendingPermitContentId);
                    _pendingPermitLeased = false;
                    _pendingPermitWatermark = evidence.Watermark;
                    _pendingPermitBarrierEpoch = _barrierEpoch;
                }
                else
                {
                    CloseRequested ??= new OutcomeReason("SinkFault");
                    return EvidenceReadiness.Fault;
                }
            }

            var beforeId = _pendingPermitContentId;
            if (!_pendingPermitReused)
            {
                if (!_pendingPermitLeased)
                {
                    if (_services!.TryLease(_pendingPermitBefore!, _recording) != LeaseAnswer.Retained)
                    {
                        CloseRequested ??= new OutcomeReason("SizeLimit");
                        ClearPendingPermit();
                        return EvidenceReadiness.Fault;
                    }

                    _pendingPermitLeased = true;
                }

                var blobAnswer = AppendBlobBounded(beforeId, _pendingPermitBefore!);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    ReleasePendingPermitLease(beforeId);
                    ClearPendingPermit();
                    return EvidenceReadiness.Fault;
                }
            }

            var cut = EvidenceCut.EffectPermit(new EvidenceSequence(_nextSequence), evidence.Request, evidence.Order, evidence.Watermark, beforeId, _pendingPermitReused);
            var answer = AppendCut(cut);
            if (answer == EvidenceReadiness.Pending)
            {
                return EvidenceReadiness.Pending;
            }

            if (answer == EvidenceReadiness.Ready)
            {
                _lastPermitBlobId = beforeId;
                _lastPermitBlobBasis = evidence.Watermark;
            }

            ReleasePendingPermitLease(beforeId);
            ClearPendingPermit();
            return answer;
        }

        private void ReleasePendingPermitLease(ContentId beforeId)
        {
            if (_pendingPermitLeased)
            {
                _services!.ReleaseLease(beforeId, _recording);
                _pendingPermitLeased = false;
            }
        }

        private void ClearPendingPermit()
        {
            _pendingPermitRequest = null;
            _pendingPermitBefore = null;
            _pendingPermitContentId = default;
            _pendingPermitReused = false;
            _pendingPermitLeased = false;
            _pendingPermitWatermark = default;
            _pendingPermitBarrierEpoch = 0;
        }

        public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            if (!_services!.TryGetAfterMaterialization(evidence.Request, out var after))
            {
                CloseRequested ??= new OutcomeReason("SinkFault");
                return EvidenceReadiness.Fault;
            }

            var afterId = after!.Snapshot.ContentId;
            if (!_writer!.ContainsBlob(afterId))
            {
                var blobAnswer = AppendBlobBounded(afterId, after);
                if (blobAnswer != EvidenceReadiness.Ready)
                {
                    return blobAnswer;
                }
            }

            _lastPermitBlobId = afterId;
            _lastPermitBlobBasis = after.Snapshot.Basis.Revision;

            var cut = EvidenceCut.TerminalCut(new EvidenceSequence(_nextSequence), evidence.Request, evidence.Order, evidence.Outcome, evidence.EffectPermitted, afterId, evidence.RejectionReason, evidence.FaultCode, evidence.Completion, evidence.Postcondition, evidence.Cancellation, evidence.Commitments);
            var answer = AppendCut(cut);
            if (answer == EvidenceReadiness.Ready)
            {
                for (var i = 0; i < evidence.Commitments.Length; i++)
                {
                    _unresolvedCommitments[(evidence.Request, evidence.Commitments[i].Ordinal)] = evidence.Commitments[i].Fingerprint;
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

            _lastPermitBlobBasis = null;
            _lastPermitBlobId = default;
            _barrierEpoch++;

            var readiness = AppendCut(EvidenceCut.ExternalMutationBarrier(new EvidenceSequence(_nextSequence), lastKnownCleanCut: new EvidenceSequence(_nextSequence - 1), firstObservedCut: new EvidenceSequence(_nextSequence), evidence.RevisionAtDetection, evidence.SourceHint, evidence.ContaminatedRequests));
            return _options.ExternalMutation == ExternalMutationPolicy.Terminate ? BarrierAnswer.RequestClose(readiness, OutcomeReason.ExternalMutation) : BarrierAnswer.Continue(readiness);
        }

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            return AppendCut(EvidenceCut.PredicateArmed(new EvidenceSequence(_nextSequence), evidence.Operation, evidence.Predicate, evidence.Operands, evidence.Fingerprint, _recordView, _scope, evidence.Causality, evidence.ArmedSequence));
        }

        public EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var witnessId = evidence.Observation.Snapshot.ContentId;
            if (!_writer!.ContainsBlob(witnessId))
            {
                var blobAnswer = AppendBlobBounded(witnessId, evidence.Observation);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    _services!.ReleaseLease(witnessId, _recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCut(EvidenceCut.PredicateResolved(new EvidenceSequence(_nextSequence), evidence.Operation, evidence.Resolution, witnessId, evidence.ResolvedSequence));
            if (answer != EvidenceReadiness.Pending)
            {
                _services!.ReleaseLease(witnessId, _recording);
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
            var snapshotId = snapshot.ContentId;
            if (!_writer!.ContainsBlob(snapshotId))
            {
                var blobAnswer = AppendBlobBounded(snapshotId, evidence.Snapshot);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    _services!.ReleaseLease(snapshotId, _recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCut(
                EvidenceCut.AssertionEvaluated(
                    new EvidenceSequence(_nextSequence),
                    _incarnation,
                    snapshot.Basis.Revision,
                    _recordView,
                    evidence.StateSourceTableVersion,
                    _scope,
                    evidence.Domain,
                    snapshotId,
                    completeForScope: snapshot.Coverage.Equals(CoverageMap.Full),
                    evidence.Predicate,
                    evidence.Operands,
                    evidence.Clauses,
                    evidence.Outcome,
                    // 証人のパスの抽出は診断用の材料で、v2.0の評価器は作らない。空の集合にboundし、でっち上げない
                    ImmutableArray<string>.Empty
                )
            );
            if (answer != EvidenceReadiness.Pending)
            {
                _services!.ReleaseLease(snapshotId, _recording);
            }

            return answer;
        }

        public EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            if (evidence.Reason.IsFulld && _unresolvedCommitments.Count > 0)
            {
                EndRecording();
                return EvidenceReadiness.Fault;
            }

            MarkTimelineLoss();
            var finalId = evidence.FinalSnapshot.Snapshot.ContentId;
            if (!_writer!.ContainsBlob(finalId))
            {
                var blobAnswer = AppendBlobBounded(finalId, evidence.FinalSnapshot, enforceBounds: false);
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

            AddReachable(finalId);
            var declared = _reachableOrder.ToArray();
            var closed = EvidenceCut.RecordingClosed(new EvidenceSequence(_nextSequence), evidence.Reason, declaredEventCount: _cutCount + 1, finalId, ImmutableArray.CreateRange(declared));
            switch (AppendCut(closed, enforceBounds: false))
            {
                case EvidenceReadiness.Fault:
                    EndRecording();
                    return EvidenceReadiness.Fault;
                case EvidenceReadiness.Pending:
                    return EvidenceReadiness.Pending;
            }

            _services!.ReleaseLease(finalId, evidence.Recording);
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
            if (_services!.TryMaterializeView(_recordView, _scope, null, out var final, out _) && final != null)
            {
                var finalId = final.Snapshot.ContentId;
                if (_writer!.ContainsBlob(finalId) || AppendBlobBounded(finalId, final, enforceBounds: false) == EvidenceReadiness.Ready)
                {
                    AddReachable(finalId);
                    var declared = _reachableOrder.ToArray();
                    _ = AppendCut(enforceBounds: false, cut: EvidenceCut.RecordingClosed(new EvidenceSequence(_nextSequence), RecordingCloseReason.Incomplete(new OutcomeReason("IncarnationChanged")), declaredEventCount: _cutCount + 1, finalId, ImmutableArray.CreateRange(declared)));
                }
            }

            EndRecording();
        }

        private EvidenceReadiness AppendCut(EvidenceCut cut, bool enforceBounds = true)
        {
            if (enforceBounds && _cutCount + 1 > _options.MaxEventCount - 1)
            {
                CloseRequested ??= new OutcomeReason("SizeLimit");
                return EvidenceReadiness.Fault;
            }

            switch (_writer!.AppendCut(cut, enforceBounds ? EvidenceByteBudget() : long.MaxValue))
            {
                case WriteAnswer.OverBudget:
                    CloseRequested ??= new OutcomeReason("SizeLimit");
                    return EvidenceReadiness.Fault;
                case WriteAnswer.Committed:
                    _nextSequence++;
                    _cutCount++;
                    TrackReachable(cut);
                    return EvidenceReadiness.Ready;
                case WriteAnswer.InFlight:
                    return EvidenceReadiness.Pending;
                default:
                    CloseRequested ??= new OutcomeReason("SinkFault");
                    return EvidenceReadiness.Fault;
            }
        }

        private EvidenceReadiness AppendBlobBounded(ContentId id, RecordMaterialization materialization, bool enforceBounds = true)
        {
            var payload = materialization.Canonical.CopyPayload();
            if (enforceBounds && payload.Length > _options.MaxBlobBytes)
            {
                CloseRequested ??= new OutcomeReason("SizeLimit");
                return EvidenceReadiness.Fault;
            }

            var budget = enforceBounds ? EvidenceByteBudget() : long.MaxValue;
            var effectiveChain = Math.Min(_options.MaxDeltaChainLength, RecordingCoordinatorOptions.StoreMaxChainLength);
            WriteAnswer written;
            var wroteDelta = false;
            if (enforceBounds && effectiveChain > 0 && _deltaBaseBytes != null && _blobDepths[_deltaBaseId] < effectiveChain && !_writer!.ContainsBlob(id))
            {
                written = _writer.AppendBlobOrDelta(id, payload, _deltaBaseId, _deltaBaseBytes, budget, out wroteDelta);
            }
            else
            {
                written = _writer!.AppendBlob(id, payload, budget);
            }

            switch (written)
            {
                case WriteAnswer.Committed:
                    int depth;
                    if (wroteDelta)
                    {
                        depth = _blobDepths[_deltaBaseId] + 1;
                    }
                    else if (!_blobDepths.TryGetValue(id, out depth))
                    {
                        depth = 0;
                    }

                    _blobDepths[id] = depth;
                    _deltaBaseBytes = payload;
                    _deltaBaseId = id;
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

            if (evidence.Operation.Equals(_lastPollOperation) && evidence.Revision.Equals(_lastPollRevision))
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
                    CloseRequested ??= new OutcomeReason("SinkFault");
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

        private long EvidenceByteBudget() => SaturatingAdd(_options.MaxArtifactBytes, _timelineWrittenBytes);

        private static long SaturatingAdd(long value, long addend) => value > long.MaxValue - addend ? long.MaxValue : value + addend;

        private EvidenceReadiness OverBudgetAnswer()
        {
            CloseRequested ??= new OutcomeReason("SizeLimit");
            return EvidenceReadiness.Fault;
        }

        private EvidenceReadiness FaultWithSink()
        {
            CloseRequested ??= new OutcomeReason("SinkFault");
            return EvidenceReadiness.Fault;
        }

        private void TrackReachable(EvidenceCut cut)
        {
            // 到達可能性の定義はEvidenceRulesの1か所だけにする。新しいカットの種類は、書く側・読む側・閉包の検証のためにまとめて1回だけ拡張する
            foreach (var contentId in EvidenceRules.ReferencedContentIds(cut))
            {
                AddReachable(contentId);
            }
        }

        private void AddReachable(ContentId id)
        {
            if (_reachableSet.Add(id))
            {
                _reachableOrder.Add(id);
            }
        }

        private void EndRecording()
        {
            _writer?.Dispose();
            _writer = null;
            _recordingActive = false;
            _recording = default;
            _scope = string.Empty;
            _recordView = default;
            _incarnation = default;
            _nextSequence = 0;
            _cutCount = 0;
            _reachableSet.Clear();
            _reachableOrder.Clear();
            ClearPendingPermit();
            _unresolvedCommitments.Clear();
            CloseRequested = null;
            _openStep = 0;
            ResetPerArtifactState();
        }

        private void ResetPerArtifactState()
        {
            _deltaBaseBytes = null;
            _deltaBaseId = default;
            _blobDepths.Clear();
            _lastPermitBlobId = default;
            _lastPermitBlobBasis = null;
            _barrierEpoch = 0;
            _timelineWrittenBytes = 0;
            _droppedTimelineEvents = 0;
            _closeGapWritten = false;
            _lastPollOperation = default;
            _lastPollRevision = default;
        }
    }
}
