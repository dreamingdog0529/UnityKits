using System;
using System.Collections.Generic;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;

namespace SignalRouter.Recording
{
    public sealed class DurableEvidenceCoordinator : IRecordingCoordinator
    {
        private readonly IArtifactStore store;
        private readonly RecordingCoordinatorOptions options;
        private IRecordObservationServices? services;

        private ArtifactWriter? writer;
        private bool recordingActive;
        private OperationId recording;
        private ViewContractRef recordView;
        private RuntimeIncarnationId incarnation;
        private string scope = string.Empty;
        private ulong nextSequence;
        private int cutCount;
        private readonly HashSet<ContentId> reachableSet = new HashSet<ContentId>();
        private readonly List<ContentId> reachableOrder = new List<ContentId>();
        private readonly Dictionary<
            (RequestId Parent, int Ordinal),
            SemanticFingerprint
        > unresolvedCommitments = new Dictionary<(RequestId, int), SemanticFingerprint>();
        private int openStep;
        private RequestId? pendingPermitRequest;
        private RecordMaterialization? pendingPermitBefore;
        private ContentId pendingPermitContentId;
        private bool pendingPermitReused;
        private bool pendingPermitLeased;
        private SourceRevision pendingPermitWatermark;
        private long pendingPermitBarrierEpoch;

        // コミットされた、または試みられた E5 バリアの数を数えます。Pending の
        // 再試行をまたいでキャッシュされた許可の判断は、リビジョンが動いて
        // いなくても、間にバリアが入れば無効になります (guarantees.md §5.3。
        // バリアをまたいだ再利用はしません)。
        private long barrierEpoch;

        // delta チェーンの状態です (1.1)。最後に追加した blob が次の delta の
        // 土台になります。深さは ContentId ごとに追っているので、重複排除に
        // 当たったことで深い delta が新しいチェックポイントに化けることは
        // ありません。
        private byte[]? deltaBaseBytes;
        private ContentId deltaBaseId;
        private readonly Dictionary<ContentId, int> blobDepths = new Dictionary<ContentId, int>();

        // 無効化トークンによる E3 の再利用です (guarantees.md §5.3)。いちばん
        // 最近に永続化されたレコードビューの blob と、それが実体化されたときの
        // ウォーターマークです。E5 バリアで消されます。バリアをまたいだ
        // チェックポイントの再利用はしません。
        private ContentId lastPermitBlobId;
        private SourceRevision? lastPermitBlobBasis;

        // TimelineTrack の集計です (recording-replay.md §3)。
        private long timelineWrittenBytes;
        private long droppedTimelineEvents;
        private bool closeGapWritten;
        private OperationId lastPollOperation;
        private SourceRevision lastPollRevision;

        public DurableEvidenceCoordinator(IArtifactStore store, RecordingCoordinatorOptions options)
        {
            this.store = store ?? throw new ArgumentNullException(nameof(store));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public IncompleteReason? CloseRequested { get; private set; }

        public RecordingAdmissionPolicy AdmissionPolicy =>
            RecordingAdmissionPolicy.RefuseUnkeyedTargets;

        public void Bind(IRecordObservationServices boundServices)
        {
            if (services != null)
            {
                throw new KernelFaultException("Bind is valid exactly once.");
            }

            services = boundServices ?? throw new ArgumentNullException(nameof(boundServices));
        }

        public EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence)
        {
            if (recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            if (
                !evidence.Profile.Equals(options.Profile.Reference)
                || !evidence.RecordView.Equals(options.Profile.RecordView)
                || !string.Equals(evidence.Scope, options.Profile.Scope, StringComparison.Ordinal)
                || !evidence.RedactionPolicy.Equals(options.Profile.RedactionPolicy)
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
            if (openStep == 0)
            {
                var created = store.Create(evidence.Recording.Value);
                if (!created.IsDurable && !options.AllowNonDurableStore)
                {
                    created.Dispose();
                    return EvidenceReadiness.Fault;
                }

                writer = new ArtifactWriter(created);
                openStep = 1;
            }

            if (openStep == 1)
            {
                switch (writer!.WriteHeader(evidence.Recording.Value, evidence.Incarnation))
                {
                    case WriteAnswer.Fault:
                        return FailOpen();
                    case WriteAnswer.InFlight:
                        return EvidenceReadiness.Pending;
                }

                openStep = 2;
            }

            if (openStep == 2)
            {
                switch (writer!.AppendProfile(options.Profile))
                {
                    case WriteAnswer.Fault:
                        return FailOpen();
                    case WriteAnswer.InFlight:
                        return EvidenceReadiness.Pending;
                }

                openStep = 3;
            }

            if (openStep == 3)
            {
                var answer = AppendBlobBounded(
                    evidence.BaseSnapshot.Snapshot.ContentId,
                    evidence.BaseSnapshot
                );
                if (answer != EvidenceReadiness.Ready)
                {
                    return answer == EvidenceReadiness.Fault ? FailOpen() : answer;
                }

                lastPermitBlobId = evidence.BaseSnapshot.Snapshot.ContentId;
                lastPermitBlobBasis = evidence.BaseSnapshot.Snapshot.Basis.Revision;
                openStep = 4;
            }

            var opened = new RecordingOpened(
                new EvidenceSequence(nextSequence),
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

            services!.ReleaseLease(evidence.BaseSnapshot.Snapshot.ContentId, evidence.Recording);
            recording = evidence.Recording;
            recordView = evidence.RecordView;
            scope = evidence.Scope;
            incarnation = evidence.Incarnation;
            recordingActive = true;
            openStep = 0;
            return EvidenceReadiness.Ready;
        }

        private EvidenceReadiness FailOpen()
        {
            writer?.Dispose();
            writer = null;
            openStep = 0;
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
            if (!recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var cut = new AdmissionCut(
                new EvidenceSequence(nextSequence),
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
                unresolvedCommitments.Remove((link.ParentRequestId, link.ContinuationOrdinal));
            }

            // E2 の障害で断るのはこの受け入れだけです。アーティファクトは
            // 書き続けられます (ADR 0015 の障害の振り分け)。
            return answer;
        }

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence)
        {
            if (!recordingActive)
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
                pendingPermitRequest.HasValue
                && pendingPermitRequest.Value.Equals(evidence.Request)
                && (
                    !pendingPermitWatermark.Equals(evidence.Watermark)
                    || pendingPermitBarrierEpoch != barrierEpoch
                )
            )
            {
                ReleasePendingPermitLease(pendingPermitContentId);
                ClearPendingPermit();
            }

            if (
                !pendingPermitRequest.HasValue
                || !pendingPermitRequest.Value.Equals(evidence.Request)
            )
            {
                if (
                    lastPermitBlobBasis.HasValue
                    && lastPermitBlobBasis.Value.Equals(evidence.Watermark)
                    && services!.RecordViewIsRevisionPure
                    && writer!.ContainsBlob(lastPermitBlobId)
                )
                {
                    // 無効化トークンです (guarantees.md §5.3)。チェックポイントが
                    // 実体化されてからウォーターマークは動いておらず、レコードビューは
                    // リビジョンの純粋な関数なので、NoRelevantMutation が示せます。
                    // 前のチェックポイントが、実体化し直さなくても、この許可の
                    // 前の状態になります。E5 がトークンを消すので、バリアのルールも
                    // 保たれます。
                    pendingPermitRequest = evidence.Request;
                    pendingPermitBefore = null;
                    pendingPermitContentId = lastPermitBlobId;
                    pendingPermitReused = true;
                    pendingPermitLeased = false;
                    pendingPermitWatermark = evidence.Watermark;
                    pendingPermitBarrierEpoch = barrierEpoch;
                }
                else if (
                    services!.TryMaterializeView(
                        recordView,
                        scope,
                        evidence.Watermark,
                        out var before,
                        out _
                    )
                )
                {
                    pendingPermitRequest = evidence.Request;
                    pendingPermitBefore = before!;
                    pendingPermitContentId = before!.Snapshot.ContentId;
                    pendingPermitReused = writer!.ContainsBlob(pendingPermitContentId);
                    pendingPermitLeased = false;
                    pendingPermitWatermark = evidence.Watermark;
                    pendingPermitBarrierEpoch = barrierEpoch;
                }
                else
                {
                    CloseRequested ??= new IncompleteReason("SinkFault");
                    return EvidenceReadiness.Fault;
                }
            }

            var beforeId = pendingPermitContentId;
            if (!pendingPermitReused)
            {
                if (!pendingPermitLeased)
                {
                    if (services!.TryLease(pendingPermitBefore!, recording) != LeaseAnswer.Retained)
                    {
                        CloseRequested ??= new IncompleteReason("SizeLimit");
                        ClearPendingPermit();
                        return EvidenceReadiness.Fault;
                    }

                    pendingPermitLeased = true;
                }

                var blobAnswer = AppendBlobBounded(beforeId, pendingPermitBefore!);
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
                new EvidenceSequence(nextSequence),
                evidence.Request,
                evidence.Order,
                evidence.Watermark,
                beforeId,
                pendingPermitReused
            );
            var answer = AppendCut(cut);
            if (answer == EvidenceReadiness.Pending)
            {
                return EvidenceReadiness.Pending;
            }

            if (answer == EvidenceReadiness.Ready)
            {
                lastPermitBlobId = beforeId;
                lastPermitBlobBasis = evidence.Watermark;
            }

            ReleasePendingPermitLease(beforeId);
            ClearPendingPermit();
            return answer;
        }

        private void ReleasePendingPermitLease(ContentId beforeId)
        {
            if (pendingPermitLeased)
            {
                services!.ReleaseLease(beforeId, recording);
                pendingPermitLeased = false;
            }
        }

        private void ClearPendingPermit()
        {
            pendingPermitRequest = null;
            pendingPermitBefore = null;
            pendingPermitContentId = default;
            pendingPermitReused = false;
            pendingPermitLeased = false;
            pendingPermitWatermark = default;
            pendingPermitBarrierEpoch = 0;
        }

        public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence)
        {
            if (!recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            if (!services!.TryGetAfterMaterialization(evidence.Request, out var after))
            {
                CloseRequested ??= new IncompleteReason("SinkFault");
                return EvidenceReadiness.Fault;
            }

            var afterId = after!.Snapshot.ContentId;
            if (!writer!.ContainsBlob(afterId))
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
            lastPermitBlobId = afterId;
            lastPermitBlobBasis = after.Snapshot.Basis.Revision;

            var cut = new TerminalCut(
                new EvidenceSequence(nextSequence),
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
                    unresolvedCommitments[(evidence.Request, evidence.Commitments[i].Ordinal)] =
                        evidence.Commitments[i].Fingerprint;
                }
            }

            return answer;
        }

        public BarrierAnswer CommitExternalMutation(BarrierEvidence evidence)
        {
            if (!recordingActive)
            {
                return BarrierAnswer.Continue(EvidenceReadiness.Ready);
            }

            // バリアをまたいだチェックポイントの再利用はしません (guarantees.md
            // §5.3)。トークンは消されますし、キャッシュされた Pending の許可の
            // 判断も、エポックを通して無効になります。これは何より先に、
            // Pending のときでも行います。
            lastPermitBlobBasis = null;
            lastPermitBlobId = default;
            barrierEpoch++;

            // 区間の端点は追加の位置です (guarantees.md §5.5)。すでに永続化された
            // 最後のカットがきれいな側の境界で、バリア自体が検出と同じか後の
            // 最初のカットです。recordingActive なら E1 はコミット済みなので、
            // nextSequence は少なくとも1です。
            var readiness = AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(nextSequence),
                    lastKnownCleanCut: new EvidenceSequence(nextSequence - 1),
                    firstObservedCut: new EvidenceSequence(nextSequence),
                    evidence.RevisionAtDetection,
                    evidence.SourceHint,
                    evidence.ContaminatedRequests
                )
            );
            return options.ExternalMutation == ExternalMutationPolicy.Terminate
                ? BarrierAnswer.RequestClose(readiness, IncompleteReason.ExternalMutation)
                : BarrierAnswer.Continue(readiness);
        }

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence)
        {
            if (!recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            // E6a はスナップショットを持ちません。証人は E6b のものです
            // (guarantees.md §5.6)。ビューの契約と観測のスコープは記録自身の
            // ものです。再生では、レコードビューの実体化に対して評価し直します。
            return AppendCut(
                new PredicateArmed(
                    new EvidenceSequence(nextSequence),
                    evidence.Operation,
                    evidence.Predicate,
                    evidence.Operands,
                    evidence.Fingerprint,
                    recordView,
                    scope,
                    evidence.Causality,
                    evidence.ArmedSequence
                )
            );
        }

        public EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence)
        {
            if (!recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var witnessId = evidence.Observation.Snapshot.ContentId;
            if (!writer!.ContainsBlob(witnessId))
            {
                var blobAnswer = AppendBlobBounded(witnessId, evidence.Observation);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    services!.ReleaseLease(witnessId, recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCut(
                new PredicateResolved(
                    new EvidenceSequence(nextSequence),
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
                services!.ReleaseLease(witnessId, recording);
            }

            return answer;
        }

        public EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence)
        {
            if (!recordingActive)
            {
                return EvidenceReadiness.Ready;
            }

            var snapshot = evidence.Snapshot.Snapshot;
            var snapshotId = snapshot.ContentId;
            if (!writer!.ContainsBlob(snapshotId))
            {
                var blobAnswer = AppendBlobBounded(snapshotId, evidence.Snapshot);
                if (blobAnswer == EvidenceReadiness.Pending)
                {
                    return EvidenceReadiness.Pending;
                }

                if (blobAnswer == EvidenceReadiness.Fault)
                {
                    services!.ReleaseLease(snapshotId, recording);
                    return EvidenceReadiness.Fault;
                }
            }

            var answer = AppendCut(
                new AssertionEvaluated(
                    new EvidenceSequence(nextSequence),
                    incarnation,
                    snapshot.Basis.Revision,
                    recordView,
                    evidence.StateSourceTableVersion,
                    scope,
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
                services!.ReleaseLease(snapshotId, recording);
            }

            return answer;
        }

        public EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence)
        {
            if (!recordingActive)
            {
                return EvidenceReadiness.Fault;
            }

            // 書く側での Completed の事前検証です (ADR 0015)。未解決の継続の約束が
            // あるまま Completed で閉じてしまうと、読む側の全員 (R3) に覆されて
            // しまいます。嘘を書くくらいなら、早く失敗させます。
            if (evidence.Reason.IsCompleted && unresolvedCommitments.Count > 0)
            {
                EndRecording();
                return EvidenceReadiness.Fault;
            }

            MarkTimelineLoss();
            var finalId = evidence.FinalSnapshot.Snapshot.ContentId;
            if (!writer!.ContainsBlob(finalId))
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
            var declared = reachableOrder.ToArray();
            var closed = new RecordingClosed(
                new EvidenceSequence(nextSequence),
                evidence.Reason,
                declaredEventCount: cutCount + 1,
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

            services!.ReleaseLease(finalId, evidence.Recording);
            EndRecording();
            return EvidenceReadiness.Ready;
        }

        public void NotifyTeardown()
        {
            if (!recordingActive)
            {
                writer?.Dispose();
                writer = null;
                return;
            }

            // ベストエフォートで永続化する Incomplete(IncarnationChanged) です。
            // ここでは観測サービスにまだ届きます (ADR 0015 の片付けの順序)。
            // 失敗した場合は、アーティファクトは読む側が Interrupted に分類する
            // ために残ります。
            MarkTimelineLoss();
            if (
                services!.TryMaterializeView(recordView, scope, null, out var final, out _)
                && final != null
            )
            {
                var finalId = final.Snapshot.ContentId;
                if (
                    writer!.ContainsBlob(finalId)
                    || AppendBlobBounded(finalId, final, enforceBounds: false)
                        == EvidenceReadiness.Ready
                )
                {
                    AddReachable(finalId);
                    var declared = reachableOrder.ToArray();
                    _ = AppendCut(
                        enforceBounds: false,
                        cut: new RecordingClosed(
                            new EvidenceSequence(nextSequence),
                            RecordingCloseReason.Incomplete(
                                new IncompleteReason("IncarnationChanged")
                            ),
                            declaredEventCount: cutCount + 1,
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
            if (enforceBounds && cutCount + 1 > options.MaxEventCount - 1)
            {
                CloseRequested ??= new IncompleteReason("SizeLimit");
                return EvidenceReadiness.Fault;
            }

            switch (writer!.AppendCut(cut, enforceBounds ? EvidenceByteBudget() : long.MaxValue))
            {
                case WriteAnswer.OverBudget:
                    CloseRequested ??= new IncompleteReason("SizeLimit");
                    return EvidenceReadiness.Fault;
                case WriteAnswer.Committed:
                    nextSequence++;
                    cutCount++;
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
            if (enforceBounds && payload.Length > options.MaxBlobBytes)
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
                options.MaxDeltaChainLength,
                RecordingCoordinatorOptions.StoreMaxChainLength
            );
            WriteAnswer written;
            var wroteDelta = false;
            if (
                enforceBounds
                && effectiveChain > 0
                && deltaBaseBytes != null
                && blobDepths[deltaBaseId] < effectiveChain
                && !writer!.ContainsBlob(id)
            )
            {
                written = writer.AppendBlobOrDelta(
                    id,
                    payload,
                    deltaBaseId,
                    deltaBaseBytes,
                    budget,
                    out wroteDelta
                );
            }
            else
            {
                written = writer!.AppendBlob(id, payload, budget);
            }

            switch (written)
            {
                case WriteAnswer.Committed:
                    int depth;
                    if (wroteDelta)
                    {
                        depth = blobDepths[deltaBaseId] + 1;
                    }
                    else if (!blobDepths.TryGetValue(id, out depth))
                    {
                        depth = 0;
                    }

                    blobDepths[id] = depth;
                    deltaBaseBytes = payload;
                    deltaBaseId = id;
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

            if (!recordingActive || options.TimelineByteBudget < 1)
            {
                return;
            }

            // まとめます。(待ち, リビジョン) ごとにポーリングは1回だけです。
            // 繰り返しても情報は増えません (recording-replay.md §3 の
            // プロファイルごとの合体)。
            if (
                evidence.Operation.Equals(lastPollOperation)
                && evidence.Revision.Equals(lastPollRevision)
            )
            {
                return;
            }

            lastPollOperation = evidence.Operation;
            lastPollRevision = evidence.Revision;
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
            var before = writer!.WrittenBytes;
            var budget = SaturatingAdd(before, options.TimelineByteBudget - timelineWrittenBytes);
            switch (writer.AppendTimeline(entry, budget))
            {
                case WriteAnswer.Committed:
                    timelineWrittenBytes += writer.WrittenBytes - before;
                    break;
                case WriteAnswer.OverBudget:
                    droppedTimelineEvents++;
                    break;
                case WriteAnswer.InFlight:
                    // v2.0 では InFlight を作るものはありません (ADR 0015)。
                    // 落としてよいレーンには再試行の義務はないので、このイベントは
                    // 失われたものとして数えます。
                    droppedTimelineEvents++;
                    break;
                default:
                    // 物理的な書き込みの障害は、あとのすべてのレコードにとって
                    // ストリームを汚してしまいます。シンクの規律は証拠レーンの
                    // ものと同じです。
                    droppedTimelineEvents++;
                    CloseRequested ??= new IncompleteReason("SinkFault");
                    break;
            }
        }

        private void MarkTimelineLoss()
        {
            // 失われたことへの印は1回だけ付けます。閉じるレコード自体と同じく
            // ベストエフォートで、バイト数の対象外です。ここで失敗しても、
            // 閉じることを妨げてはいけません。
            if (!closeGapWritten && droppedTimelineEvents > 0 && options.TimelineByteBudget > 0)
            {
                closeGapWritten = true;
                _ = writer!.AppendTimeline(
                    TimelineRecord.Gap(droppedTimelineEvents),
                    long.MaxValue
                );
            }
        }

        private long EvidenceByteBudget() =>
            SaturatingAdd(options.MaxArtifactBytes, timelineWrittenBytes);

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
            if (reachableSet.Add(id))
            {
                reachableOrder.Add(id);
            }
        }

        private void EndRecording()
        {
            writer?.Dispose();
            writer = null;
            recordingActive = false;
            recording = default;
            scope = string.Empty;
            recordView = default;
            incarnation = default;
            nextSequence = 0;
            cutCount = 0;
            reachableSet.Clear();
            reachableOrder.Clear();
            ClearPendingPermit();
            unresolvedCommitments.Clear();
            CloseRequested = null;
            openStep = 0;
            ResetPerArtifactState();
        }

        private void ResetPerArtifactState()
        {
            deltaBaseBytes = null;
            deltaBaseId = default;
            blobDepths.Clear();
            lastPermitBlobId = default;
            lastPermitBlobBasis = null;
            barrierEpoch = 0;
            timelineWrittenBytes = 0;
            droppedTimelineEvents = 0;
            closeGapWritten = false;
            lastPollOperation = default;
            lastPollRevision = default;
        }
    }
}
