using System;
using System.Collections.Generic;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Recording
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
        private readonly Dictionary<
            (RequestId Parent, int Ordinal),
            SemanticFingerprint
        > _unresolvedCommitments = new Dictionary<(RequestId, int), SemanticFingerprint>();
        private int _openStep;
        private RequestId? _pendingPermitRequest;
        private RecordMaterialization? _pendingPermitBefore;
        private ContentId _pendingPermitContentId;
        private bool _pendingPermitReused;
        private bool _pendingPermitLeased;
        private SourceRevision _pendingPermitWatermark;
        private long _pendingPermitBarrierEpoch;

        // コミットされた、または試みられた E5 バリアの数を数えます。Pending の
        // 再試行をまたいでキャッシュされた許可の判断は、リビジョンが動いて
        // いなくても、間にバリアが入れば無効になります (guarantees.md §5.3。
        // バリアをまたいだ再利用はしません)。
        private long _barrierEpoch;

        // delta チェーンの状態です (1.1)。最後に追加した blob が次の delta の
        // 土台になります。深さは ContentId ごとに追っているので、重複排除に
        // 当たったことで深い delta が新しいチェックポイントに化けることは
        // ありません。
        private byte[]? _deltaBaseBytes;
        private ContentId _deltaBaseId;
        private readonly Dictionary<ContentId, int> _blobDepths = new Dictionary<ContentId, int>();

        // 無効化トークンによる E3 の再利用です (guarantees.md §5.3)。いちばん
        // 最近に永続化されたレコードビューの blob と、それが実体化されたときの
        // ウォーターマークです。E5 バリアで消されます。バリアをまたいだ
        // チェックポイントの再利用はしません。
        private ContentId _lastPermitBlobId;
        private SourceRevision? _lastPermitBlobBasis;

        // TimelineTrack の集計です (recording-replay.md §3)。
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

        public IncompleteReason? CloseRequested { get; private set; }

        public RecordingAdmissionPolicy AdmissionPolicy =>
            RecordingAdmissionPolicy.RefuseUnkeyedTargets;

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

            if (
                !evidence.Profile.Equals(_options.Profile.Reference)
                || !evidence.RecordView.Equals(_options.Profile.RecordView)
                || !string.Equals(evidence.Scope, _options.Profile.Scope, StringComparison.Ordinal)
                || !evidence.RedactionPolicy.Equals(_options.Profile.RedactionPolicy)
            )
            {
                // プロファイルを決める open のフィールドは、どれも埋め込まれた
                // ドキュメントと一致していないといけません。E1 が固定するのは
                // 参照だけなので、ビューやスコープ、秘匿の方針が食い違っていると、
                // 再生では適用されないルールのもとで記録してしまいます (ADR 0016)。
                return EvidenceReadiness.Fault;
            }

            // open は再開できる手順の並びにしています。保存側の答えが Pending
            // だったとき、足りない手順だけをやり直し、レコードが重複することは
            // ありません。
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
                var answer = AppendBlobBounded(
                    evidence.BaseSnapshot.Snapshot.ContentId,
                    evidence.BaseSnapshot
                );
                if (answer != EvidenceReadiness.Ready)
                {
                    return answer == EvidenceReadiness.Fault ? FailOpen() : answer;
                }

                _lastPermitBlobId = evidence.BaseSnapshot.Snapshot.ContentId;
                _lastPermitBlobBasis = evidence.BaseSnapshot.Snapshot.Basis.Revision;
                _openStep = 4;
            }

            var opened = new RecordingOpened(
                new EvidenceSequence(_nextSequence),
                evidence.Profile,
                evidence.RecordView,
                evidence.RedactionPolicy,
                evidence.Catalog.CompletionBindings,
                evidence.Catalog.StateSourceContracts,
                evidence.Catalog.PredicateContracts,
                evidence.Incarnation,
                evidence.BaseSnapshot.Snapshot.ContentId
            );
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
            // 失敗した open でも、アーティファクトごとの状態はすでに下準備されて
            // います (土台の blob が delta の土台とトークンを決め、書き込みの障害は
            // CloseRequested を立てます)。残ってしまうと次のアーティファクトを
            // 汚してしまいます。古い delta の土台は例外になり、立ったままの
            // 閉じる要求はそれを閉じてしまいます。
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

            var cut = new AdmissionCut(
                new EvidenceSequence(_nextSequence),
                evidence.Request,
                evidence.Order,
                evidence.Fingerprint,
                evidence.Invocation,
                evidence.Arguments,
                evidence.ResolvedTarget,
                evidence.Envelope
            );
            var answer = AppendCut(cut);
            if (
                answer == EvidenceReadiness.Ready
                && evidence.Envelope.Causality.Kind == CausalityKind.Continuation
            )
            {
                var link = evidence.Envelope.Causality.Continuation!.Value;
                _unresolvedCommitments.Remove((link.ParentRequestId, link.ContinuationOrdinal));
            }

            // E2 の障害で断るのはこの受け入れだけです。アーティファクトは
            // 書き続けられます (ADR 0015 の障害の振り分け)。
            return answer;
        }

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            // 許可は再開できる手順にしています。再利用の判断とリースは Pending の
            // 再試行をまたいでキャッシュされるので、再試行で reusedCheckpointBlob が
            // ひっくり返ることはありません (自分が書いた blob がチェックポイントに
            // 読めてしまいます) し、リースが漏れたり重複したりもしません。ただ、
            // キャッシュされた判断が語れるのは、それが下された世界のことだけです。
            // ウォーターマークが進んだり、間に E5 バリアが入ったりしたら無効に
            // なります (guarantees.md §5.3)。解放して、現在のウォーターマークで
            // 判断し直します。
            if (
                _pendingPermitRequest.HasValue
                && _pendingPermitRequest.Value.Equals(evidence.Request)
                && (
                    !_pendingPermitWatermark.Equals(evidence.Watermark)
                    || _pendingPermitBarrierEpoch != _barrierEpoch
                )
            )
            {
                ReleasePendingPermitLease(_pendingPermitContentId);
                ClearPendingPermit();
            }

            if (
                !_pendingPermitRequest.HasValue
                || !_pendingPermitRequest.Value.Equals(evidence.Request)
            )
            {
                if (
                    _lastPermitBlobBasis.HasValue
                    && _lastPermitBlobBasis.Value.Equals(evidence.Watermark)
                    && _services!.RecordViewIsRevisionPure
                    && _writer!.ContainsBlob(_lastPermitBlobId)
                )
                {
                    // 無効化トークンです (guarantees.md §5.3)。チェックポイントが
                    // 実体化されてからウォーターマークは動いておらず、レコードビューは
                    // リビジョンの純粋な関数なので、NoRelevantMutation が示せます。
                    // 前のチェックポイントが、実体化し直さなくても、この許可の
                    // 前の状態になります。E5 がトークンを消すので、バリアのルールも
                    // 保たれます。
                    _pendingPermitRequest = evidence.Request;
                    _pendingPermitBefore = null;
                    _pendingPermitContentId = _lastPermitBlobId;
                    _pendingPermitReused = true;
                    _pendingPermitLeased = false;
                    _pendingPermitWatermark = evidence.Watermark;
                    _pendingPermitBarrierEpoch = _barrierEpoch;
                }
                else if (
                    _services!.TryMaterializeView(
                        _recordView,
                        _scope,
                        evidence.Watermark,
                        out var before,
                        out _
                    )
                )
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
                    CloseRequested ??= new IncompleteReason("SinkFault");
                    return EvidenceReadiness.Fault;
                }
            }

            var beforeId = _pendingPermitContentId;
            if (!_pendingPermitReused)
            {
                if (!_pendingPermitLeased)
                {
                    if (
                        _services!.TryLease(_pendingPermitBefore!, _recording)
                        != LeaseAnswer.Retained
                    )
                    {
                        CloseRequested ??= new IncompleteReason("SizeLimit");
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

            var cut = new EffectPermit(
                new EvidenceSequence(_nextSequence),
                evidence.Request,
                evidence.Order,
                evidence.Watermark,
                beforeId,
                _pendingPermitReused
            );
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
                CloseRequested ??= new IncompleteReason("SinkFault");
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

            // 後の状態がいちばん新しいレコードビューのチェックポイントです。
            // ウォーターマークが動いていない次の E3 では、トークンの条件のもとで
            // これを再利用します。
            _lastPermitBlobId = afterId;
            _lastPermitBlobBasis = after.Snapshot.Basis.Revision;

            var cut = new TerminalCut(
                new EvidenceSequence(_nextSequence),
                evidence.Request,
                evidence.Order,
                evidence.Outcome,
                evidence.EffectPermitted,
                afterId,
                evidence.RejectionReason,
                evidence.FaultCode,
                evidence.Completion,
                evidence.Postcondition,
                evidence.Cancellation,
                evidence.Commitments
            );
            var answer = AppendCut(cut);
            if (answer == EvidenceReadiness.Ready)
            {
                for (var i = 0; i < evidence.Commitments.Count; i++)
                {
                    _unresolvedCommitments[(evidence.Request, evidence.Commitments[i].Ordinal)] =
                        evidence.Commitments[i].Fingerprint;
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

            // バリアをまたいだチェックポイントの再利用はしません (guarantees.md
            // §5.3)。トークンは消されますし、キャッシュされた Pending の許可の
            // 判断も、エポックを通して無効になります。これは何より先に、
            // Pending のときでも行います。
            _lastPermitBlobBasis = null;
            _lastPermitBlobId = default;
            _barrierEpoch++;

            // 区間の端点は追加の位置です (guarantees.md §5.5)。すでに永続化された
            // 最後のカットがきれいな側の境界で、バリア自体が検出と同じか後の
            // 最初のカットです。recordingActive なら E1 はコミット済みなので、
            // nextSequence は少なくとも1です。
            var readiness = AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(_nextSequence),
                    lastKnownCleanCut: new EvidenceSequence(_nextSequence - 1),
                    firstObservedCut: new EvidenceSequence(_nextSequence),
                    evidence.RevisionAtDetection,
                    evidence.SourceHint,
                    evidence.ContaminatedRequests
                )
            );
            return _options.ExternalMutation == ExternalMutationPolicy.Terminate
                ? BarrierAnswer.RequestClose(readiness, IncompleteReason.ExternalMutation)
                : BarrierAnswer.Continue(readiness);
        }

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence)
        {
            if (!_recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            // E6a はスナップショットを持ちません。証人は E6b のものです
            // (guarantees.md §5.6)。ビューの契約と観測のスコープは記録自身の
            // ものです。再生では、レコードビューの実体化に対して評価し直します。
            return AppendCut(
                new PredicateArmed(
                    new EvidenceSequence(_nextSequence),
                    evidence.Operation,
                    evidence.Predicate,
                    evidence.Operands,
                    evidence.Fingerprint,
                    _recordView,
                    _scope,
                    evidence.Causality,
                    evidence.ArmedSequence
                )
            );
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

            var answer = AppendCut(
                new PredicateResolved(
                    new EvidenceSequence(_nextSequence),
                    evidence.Operation,
                    evidence.Resolution,
                    witnessId,
                    evidence.ResolvedSequence
                )
            );
            if (answer != EvidenceReadiness.Pending)
            {
                // カット単位の解放です (ADR 0015)。カーネルはその箇所で証人を
                // リースしていて、ピンはどちらの場合も最後の答えで終わります。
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
                new AssertionEvaluated(
                    new EvidenceSequence(_nextSequence),
                    _incarnation,
                    snapshot.Basis.Revision,
                    _recordView,
                    evidence.StateSourceTableVersion,
                    _scope,
                    evidence.Domain,
                    snapshotId,
                    completeForScope: snapshot.Completeness.Equals(CompletenessMap.Complete),
                    evidence.Predicate,
                    evidence.Operands,
                    evidence.Clauses,
                    evidence.Outcome,
                    // 証人のパスの抽出は診断用の材料で、v2.0 の評価器は作りません。
                    // 空の集合に bound して、でっち上げることはしません
                    // (guarantees.md §5.10)。
                    ValueArray<string>.Empty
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

            // 書く側での Completed の事前検証です (ADR 0015)。未解決の継続の約束が
            // あるまま Completed で閉じてしまうと、読む側の全員 (R3) に覆されて
            // しまいます。嘘を書くくらいなら、早く失敗させます。
            if (evidence.Reason.IsCompleted && _unresolvedCommitments.Count > 0)
            {
                EndRecording();
                return EvidenceReadiness.Fault;
            }

            MarkTimelineLoss();
            var finalId = evidence.FinalSnapshot.Snapshot.ContentId;
            if (!_writer!.ContainsBlob(finalId))
            {
                var blobAnswer = AppendBlobBounded(
                    finalId,
                    evidence.FinalSnapshot,
                    enforceBounds: false
                );
                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    // 閉じることがコミットできません。カーネルはこの答えで
                    // NotRecording に戻り、コーディネーターもそれに合わせて
                    // 終わらないといけません。ライターが残ってしまうと、
                    // 次の記録を飲み込んでしまいます。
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
            var closed = new RecordingClosed(
                new EvidenceSequence(_nextSequence),
                evidence.Reason,
                declaredEventCount: _cutCount + 1,
                finalId,
                ValueArray<ContentId>.From(declared)
            );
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

            // ベストエフォートで永続化する Incomplete(IncarnationChanged) です。
            // ここでは観測サービスにまだ届きます (ADR 0015 の片付けの順序)。
            // 失敗した場合は、アーティファクトは読む側が Interrupted に分類する
            // ために残ります。
            MarkTimelineLoss();
            if (
                _services!.TryMaterializeView(_recordView, _scope, null, out var final, out _)
                && final != null
            )
            {
                var finalId = final.Snapshot.ContentId;
                if (
                    _writer!.ContainsBlob(finalId)
                    || AppendBlobBounded(finalId, final, enforceBounds: false)
                        == EvidenceReadiness.Ready
                )
                {
                    AddReachable(finalId);
                    var declared = _reachableOrder.ToArray();
                    _ = AppendCut(
                        enforceBounds: false,
                        cut: new RecordingClosed(
                            new EvidenceSequence(_nextSequence),
                            RecordingCloseReason.Incomplete(
                                new IncompleteReason("IncarnationChanged")
                            ),
                            declaredEventCount: _cutCount + 1,
                            finalId,
                            ValueArray<ContentId>.From(declared)
                        )
                    );
                }
            }

            EndRecording();
        }

        private EvidenceReadiness AppendCut(EvidenceCut cut, bool enforceBounds = true)
        {
            // カットの枠を1つ E7 のために空けておきます。宣言された MaxEventCount を
            // ファイル上で超えることがないようにするためです。閉じる以外のカットは
            // 1つ手前で止まり、閉じる分は空けておいた枠へ追加されます。バイト数の
            // ほうは、閉じる以外のレコードがフレーム化された全体の大きさを
            // MaxArtifactBytes に対して事前に確かめます。最後の blob と E7 は
            // バイト数の対象外です。アーティファクトはいつでも正直に終われないと
            // いけません (guarantees.md §8; RecordingCoordinatorOptions)。
            if (enforceBounds && _cutCount + 1 > _options.MaxEventCount - 1)
            {
                CloseRequested ??= new IncompleteReason("SizeLimit");
                return EvidenceReadiness.Fault;
            }

            switch (_writer!.AppendCut(cut, enforceBounds ? EvidenceByteBudget() : long.MaxValue))
            {
                case WriteAnswer.OverBudget:
                    CloseRequested ??= new IncompleteReason("SizeLimit");
                    return EvidenceReadiness.Fault;
                case WriteAnswer.Committed:
                    _nextSequence++;
                    _cutCount++;
                    TrackReachable(cut);
                    return EvidenceReadiness.Ready;
                case WriteAnswer.InFlight:
                    return EvidenceReadiness.Pending;
                default:
                    CloseRequested ??= new IncompleteReason("SinkFault");
                    return EvidenceReadiness.Fault;
            }
        }

        private EvidenceReadiness AppendBlobBounded(
            ContentId id,
            RecordMaterialization materialization,
            bool enforceBounds = true
        )
        {
            var payload = materialization.Canonical.CopyPayload();
            if (enforceBounds && payload.Length > _options.MaxBlobBytes)
            {
                CloseRequested ??= new IncompleteReason("SizeLimit");
                return EvidenceReadiness.Fault;
            }

            // チェーンの上限が許す間は、前の blob に対して delta で符号化します
            // (recording-replay.md §4)。どの delta も base → result を記録します。
            // 上限があるおかげで、定期的にフルのチェックポイントが入ります。
            // 閉じる経路 (enforceBounds: false) はいつもフルで書きます。
            // アーティファクトの最後のチェックポイントがチェーンに頼ることは
            // ありません。
            var budget = enforceBounds ? EvidenceByteBudget() : long.MaxValue;
            var effectiveChain = Math.Min(
                _options.MaxDeltaChainLength,
                RecordingCoordinatorOptions.StoreMaxChainLength
            );
            WriteAnswer written;
            var wroteDelta = false;
            if (
                enforceBounds
                && effectiveChain > 0
                && _deltaBaseBytes != null
                && _blobDepths[_deltaBaseId] < effectiveChain
                && !_writer!.ContainsBlob(id)
            )
            {
                written = _writer.AppendBlobOrDelta(
                    id,
                    payload,
                    _deltaBaseId,
                    _deltaBaseBytes,
                    budget,
                    out wroteDelta
                );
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

            // まとめます。(待ち, リビジョン) ごとにポーリングは1回だけです。
            // 繰り返しても情報は増えません (recording-replay.md §3 の
            // プロファイルごとの合体)。
            if (
                evidence.Operation.Equals(_lastPollOperation)
                && evidence.Revision.Equals(_lastPollRevision)
            )
            {
                return;
            }

            _lastPollOperation = evidence.Operation;
            _lastPollRevision = evidence.Revision;
            AppendTimelineRecord(
                TimelineRecord.WaitPoll(evidence.Operation, evidence.Predicate, evidence.Revision)
            );
        }

        private void AppendTimelineRecord(TimelineRecord entry)
        {
            // このレーンが使うのは自分自身のバイト予算だけです。タイムラインの
            // バイトは同じ量だけ証拠の天井を引き上げます (EvidenceByteBudget を
            // 見てください)。なので、落としてよいレーンが、落としてはいけない
            // レーンに必要な容量を食うことはありません。宣言されたファイルの
            // 上限は MaxArtifactBytes + TimelineByteBudget です。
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
                    // v2.0 では InFlight を作るものはありません (ADR 0015)。
                    // 落としてよいレーンには再試行の義務はないので、このイベントは
                    // 失われたものとして数えます。
                    _droppedTimelineEvents++;
                    break;
                default:
                    // 物理的な書き込みの障害は、あとのすべてのレコードにとって
                    // ストリームを汚してしまいます。シンクの規律は証拠レーンの
                    // ものと同じです。
                    _droppedTimelineEvents++;
                    CloseRequested ??= new IncompleteReason("SinkFault");
                    break;
            }
        }

        private void MarkTimelineLoss()
        {
            // 失われたことへの印は1回だけ付けます。閉じるレコード自体と同じく
            // ベストエフォートで、バイト数の対象外です。ここで失敗しても、
            // 閉じることを妨げてはいけません。
            if (!_closeGapWritten && _droppedTimelineEvents > 0 && _options.TimelineByteBudget > 0)
            {
                _closeGapWritten = true;
                _ = _writer!.AppendTimeline(
                    TimelineRecord.Gap(_droppedTimelineEvents),
                    long.MaxValue
                );
            }
        }

        private long EvidenceByteBudget() =>
            SaturatingAdd(_options.MaxArtifactBytes, _timelineWrittenBytes);

        private static long SaturatingAdd(long value, long addend) =>
            value > long.MaxValue - addend ? long.MaxValue : value + addend;

        private EvidenceReadiness OverBudgetAnswer()
        {
            CloseRequested ??= new IncompleteReason("SizeLimit");
            return EvidenceReadiness.Fault;
        }

        private EvidenceReadiness FaultWithSink()
        {
            CloseRequested ??= new IncompleteReason("SinkFault");
            return EvidenceReadiness.Fault;
        }

        private void TrackReachable(EvidenceCut cut)
        {
            // 共有された唯一の定義です (EvidenceSemantics)。新しいカットの種類は、
            // 書く側と読む側と閉包の検証のために、到達可能性をまとめて1回だけ
            // 拡張します。
            foreach (var contentId in EvidenceSemantics.ReferencedContentIds(cut))
            {
                AddReachable(contentId);
            }
        }

        // 最初に参照された順です。ダイジェストの描き方に頼らずに決定的になります。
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
