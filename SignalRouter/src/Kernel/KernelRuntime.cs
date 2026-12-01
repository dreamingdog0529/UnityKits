using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using SignalRouter.AdapterSdk;
using SignalRouter.Contracts;

namespace SignalRouter.Kernel
{
    public sealed class KernelRuntime : IPumpable
    {
        private const string KernelViewId = "kernel-raw";

        // このカーネルではコントラクトの登録はブートストラップのときだけなので、
        // 状態ソースの表のバージョンは、インカーネーションの間ずっと固定です
        // （SnapshotCatalog と、すべての E8 のカットは、作りからして一致します）。
        private const int BootstrapStateSourceTableVersion = 1;

        // カーネルが決めた、許可証より前のキャンセルの処分です（ADR 0015）。
        private const string PreEffectDisposition = "PreEffect";

        // キャッシュしています。EventKind の構築は、アクセスのたびに検証するためです（performance track D1a）。
        private static readonly EventKind _recordingLifecycleKind = new EventKind(
            "RecordingLifecycle"
        );

        private readonly KernelOptions _options;
        private readonly IEvidenceCoordinator _coordinator;
        private readonly Mailbox _mailbox;
        private readonly NodeStore _nodeStore;
        private readonly SourceSlotTable _sourceTable;
        private readonly RecoveryIndex _recoveryIndex;
        private readonly StatusBoard _statusBoard;
        private readonly KernelTraceRing _trace;
        private readonly ViewContractRef _kernelView;

        private readonly Dictionary<
            CapabilityContractRef,
            CapabilityContractDescriptor
        > _capabilityContracts =
            new Dictionary<CapabilityContractRef, CapabilityContractDescriptor>();

        private readonly Dictionary<PredicateContractRef, PredicateDefinition> _predicateContracts =
            new Dictionary<PredicateContractRef, PredicateDefinition>();

        private readonly Dictionary<ViewContractRef, ViewContractDescriptor> _viewContracts =
            new Dictionary<ViewContractRef, ViewContractDescriptor>();

        private readonly Dictionary<OperationId, PinnedSnapshot> _pinnedSnapshots =
            new Dictionary<OperationId, PinnedSnapshot>();

        private readonly Queue<SnapshotRequestMessage> _deferredSnapshots =
            new Queue<SnapshotRequestMessage>();

        private readonly StateStore _stateStore;
        private readonly TimelineIndex _timeline;

        private readonly Dictionary<RequestId, RecordMaterialization> _afterBases =
            new Dictionary<RequestId, RecordMaterialization>();

        private readonly Queue<Interaction> _admitted = new Queue<Interaction>();
        private readonly List<Interaction> _committingEvidence = new List<Interaction>();
        private readonly Dictionary<OperationId, WaitEntry> _waits =
            new Dictionary<OperationId, WaitEntry>();

        // セットされた待機のタイムアウトの順序です。期限が来たエントリは、ポンプごとの
        // 走査ではなく O(log n) で取り出せますし、どの解決の経路も自分のエントリを
        // 本当に取り除くので、タイムアウトなしでセットされた待機がトゥームストーンとして
        // 残ることは決してありません（performance-track finding A4）。
        private readonly DeadlineIndex<OperationId> _waitDeadlines =
            new DeadlineIndex<OperationId>();

        private Interaction? _active;

        // FIFO です。複数の受理が同時に E2 の Pending で止まることがあります（止まった
        // 人間の提出と継続の子、閉じるフェンスの吸い上げ）。スロットが1つだけだと、
        // 前のものが黙って上書きされてしまいます。
        private readonly Queue<SubmissionMessage> _stalledAdmissions =
            new Queue<SubmissionMessage>();
        private bool _started;
        private readonly ProjectionScratch _projectionScratch = new ProjectionScratch();
        private bool _sampledVisibleToAgent;
        private bool _sampledVisibleToRecord;
        private ViewContractDescriptor? _kernelRawRecordView;
        private ViewContractDescriptor? _kernelRawAgentView;
        private bool _tornDown;
        private int _pumping;
        private long _lastMonotonic = long.MinValue;
        private ulong _logicalOrderCounter;
        private ulong _nonceCounter;
        private long _waitCounter;
        private ulong _lastWaitEvaluationRevision;
        private long _currentLogicalNow;
        private int _pumpObservationBytesRemaining;
        private int _pumpObservationNodesRemaining;
        private bool _deferredSnapshotServed;
        private ulong _timelineObservedRevision;
        private bool _timelineGapPending;
        private ulong _timelineSequence;
        private ulong _lastCauseRevision;
        private LogicalOrder? _lastCause;
        private SecurityDomainId _gateHolder;
        private bool _gated;
        private IEffectExecutor? _executor;
        private volatile bool _executingEffect;
        private readonly bool _coordinatorIsNoOp;

        // 記録のライフサイクルです（ADR 0015）。カーネルがフェンスと所属の真実を持ち、
        // コーディネーターが永続化を持ちます。注入されたコーディネーターに記録の窓口が
        // ないときは Null です。
        private readonly IRecordingCoordinator? _recordingCoordinator;
        private RecordingPhase _recordingPhase;
        private OperationId _recordingOperation;
        private IRecordingObserver? _recordingObserver;
        private RecordingOpenRequest? _recordingRequest;
        private OpenEvidence? _pendingOpenEvidence;
        private CloseEvidence? _pendingCloseEvidence;
        private RecordingCloseReason _pendingCloseReason;
        private long _recordingCounter;

        // E5/E6/E8 の義務のキューです。厳密な FIFO で、再試行は先頭だけなので、
        // 成果物のストリームの順序は、作られた順序と一致します。解決のカットが、
        // セットされたカットより前に永続化されることは決してありません（reader rule R1）。
        // また、外部の変更のあとに作られた証拠は、そのバリアの後ろに残ります。
        // 外部の変更は、他の証拠が間に入るまで、キューの末尾のバリアにまとめられます
        // （ADR 0015。guarantees.md §5.5 は、点ではなく区間を記録します）。Pending の
        // 答えは、先頭をターンをまたいで留めたままにします。一時的なシンクの圧迫で
        // 悪くなるのは遅さだけで、成果物は悪くなりません。
        private readonly List<object> _recordingEvidenceQueue = new List<object>();
        private ulong _recordingViewSequence;

        private enum RecordingPhase
        {
            NotRecording,
            OpeningDraining,
            OpeningCommitting,
            Active,
            ClosingDraining,
            ClosingCommitting,
        }

        public KernelRuntime(
            RuntimeIncarnationId incarnation,
            KernelOptions options,
            IEvidenceCoordinator? evidenceCoordinator = null
        )
        {
            this._options = options ?? throw new ArgumentNullException(nameof(options));
            _coordinator = evidenceCoordinator ?? NoOpEvidenceCoordinator.Instance;
            // 明示的な何もしない実装では、すべての義務が空なので、カーネルは受理の証拠
            // （記録された引数の射影を含みます）を作ること自体をまるごと省きます。
            // 記録がオフの受理で、新しく払うものは何もありません。
            _coordinatorIsNoOp = ReferenceEquals(_coordinator, NoOpEvidenceCoordinator.Instance);
            _recordingCoordinator = _coordinator as IRecordingCoordinator;
            _mailbox = new Mailbox(options);
            _nodeStore = new NodeStore(incarnation);
            _sourceTable = new SourceSlotTable();
            _recoveryIndex = new RecoveryIndex(
                options.RecoveryIndexPendingCapacity,
                options.RecoveryIndexTerminalCapacity,
                options.RecoveryIndexTerminalRetentionLogicalTime
            );
            _statusBoard = new StatusBoard();
            _trace = new KernelTraceRing(options.TraceRingCapacity, options.TraceRingByteCapacity);
            _kernelView = new ViewContractRef(
                new ViewContractId(KernelViewId),
                new ContractVersion(1, 0)
            );
            _stateStore = new StateStore(
                options.StateStoreMaxBlobBytes,
                options.StateStoreMaxTotalBytes
            );
            _timeline = new TimelineIndex(_stateStore, options);
            Bootstrap = new BootstrapRegistry(this);
            Registry = new NodeRegistryFacade(this);
            Ingress = new IngressSink(this);
            Completions = new CompletionSink(this);
            Control = new ControlFacade(this);
            RecordObservation = new RecordObservationFacade(this);
            Recording = new RecordingControlFacade(this);
        }

        public RuntimeIncarnationId Incarnation => _nodeStore.Incarnation;

        public IBootstrapRegistry Bootstrap { get; }

        public INodeRegistry Registry { get; }

        public IIngressSink Ingress { get; }

        public IEffectCompletionSink Completions { get; }

        public IKernelQueries Queries => _statusBoard;

        public IKernelControl Control { get; }

        public KernelTraceRing Trace => _trace;

        public TimelineIndex Timeline => _timeline;

        public IRecordObservationServices RecordObservation { get; }

        public IRecordingControl Recording { get; }

        public void Start(IEffectExecutor effectExecutor)
        {
            if (_started)
            {
                throw new KernelFaultException("The runtime is already started.");
            }

            _executor = effectExecutor ?? throw new ArgumentNullException(nameof(effectExecutor));
            _executor.Attach(Completions);

            // ソースの登録はブートストラップのときだけなので、ファミリーごとの
            // サンプリング公開の答えは、ここから先は凍結されます。セットされた待機の
            // たびにレジストリを走査し直すのではなく、キャッシュします（review finding on P1d）。
            _sampledVisibleToAgent = _sourceTable.HasSampledVisibleTo(ViewFamily.Agent);
            _sampledVisibleToRecord = _sourceTable.HasSampledVisibleTo(ViewFamily.Record);

            // 組み立ての継ぎ目です（ADR 0015）。コーディネーターは、ポンプスレッドの
            // 観測サービスを、どのコールバックよりも前に、ちょうど1回だけ受け取ります。
            _recordingCoordinator?.Bind(RecordObservation);
            _started = true;
        }

        public PumpReport Pump(PumpBudget budget)
        {
            if (Interlocked.CompareExchange(ref _pumping, 1, 0) != 0)
            {
                throw new KernelFaultException(
                    "Concurrent pumping: the kernel has a single consumer."
                );
            }

            try
            {
                if (!_started)
                {
                    throw new KernelFaultException("Pump before Start.");
                }

                CheckMonotonic();
                _currentLogicalNow = budget.LogicalNow.Value;
                _pumpObservationBytesRemaining = _options.ObservationBudgetBytes;
                _pumpObservationNodesRemaining = _options.ObservationBudgetNodes;
                _deferredSnapshotServed = false;

                if (!_tornDown)
                {
                    // ステータスのスナップショットは、変わったときにだけ公開し直します。受理、
                    // 終端のコミット、撤収は、それぞれの変更の場所で公開しますし、保持期間の
                    // 期限切れは、エントリを実際に取り除いたときにちょうどここで公開します。
                    // 静かなポンプは何も作り直しません。アイドル時のコストが、保持している
                    // 終端の数に比例しなくなります（performance-track finding A1）。
                    if (_recoveryIndex.ExpireTerminals(_currentLogicalNow))
                    {
                        PublishStatus();
                    }

                    ResolveTimedOutWaits();
                }

                var turns = 0;
                while (turns < budget.MaxTurns && !DeadlinePassed(budget))
                {
                    if (!RunOneTurn())
                    {
                        break;
                    }

                    turns++;
                    ReevaluateWaitsIfRevisionAdvanced();
                }

                if (!_tornDown)
                {
                    RunCheckpointFeed(budget);
                }

                return BuildReport(turns);
            }
            finally
            {
                Volatile.Write(ref _pumping, 0);
            }
        }

        private bool RunOneTurn()
        {
            // 先送りされたスナップショットは、新しく引き受けた制御の仕事の前に、新しい
            // ポンプの予算に対して再開します。古い順に、ポンプごとに1回なので、制御の
            // トラフィックが続いても、それが飢えることは決してありません（ADR 0011）。
            if (!_tornDown && !_deferredSnapshotServed && _deferredSnapshots.Count > 0)
            {
                _deferredSnapshotServed = true;
                ProcessSnapshotRequest(_deferredSnapshots.Dequeue());
                return true;
            }

            if (_mailbox.TryDequeueControl(out var control))
            {
                ProcessControl(control);
                return true;
            }

            if (TryProgressCommitting())
            {
                return true;
            }

            if (!_tornDown && TryProgressRecordingLifecycle())
            {
                return true;
            }

            if (_tornDown)
            {
                // インカーネーションは終わりました。古い提出にはフェンスをかけ、古い
                // 公開は落とします。必ず、明示的な答えかトレースと一緒にです。
                if (_mailbox.TryDequeueSubmission(out var staleSubmission))
                {
                    Reject(staleSubmission.Submission, RejectionReason.IncarnationMismatch);
                    return true;
                }

                if (_mailbox.TryDequeuePublication(out var stalePublication))
                {
                    Emit(
                        new EventKind("PublicationRejected"),
                        stalePublication.Publication.Causation,
                        detailCode: "TornDown"
                    );
                    return true;
                }

                return false;
            }

            // ソースの公開も変更です。フェンスの間はずっと凍結されたままになります。
            // とくに重要なのは Committing のフェーズの間です。基盤／最終のスナップショットが
            // 固定されたあと、E1/E7 が永続化される前にリビジョンが進んでしまうと、
            // 線形化のカットが無効になってしまいます。
            if (
                _recordingPhase == RecordingPhase.NotRecording
                || _recordingPhase == RecordingPhase.Active
            )
            {
                if (_mailbox.TryDequeuePublication(out var publication))
                {
                    AdoptPublication(publication);
                    return true;
                }
            }

            // 証拠のキューは、キューに入っていないカットを追加できるターンの行動より前に
            // 吸い上げられます。変更とそのバリアの間に受理や効果のカットがコミットされると、
            // 汚染より前だったと誤って読めてしまいます。公開はこの地点より上で取り出される
            // ので、公開の集中は、キューの末尾のバリアにまとめられ続けます。
            if (TryProgressRecordingEvidence())
            {
                return true;
            }

            if (_recordingEvidenceQueue.Count > 0)
            {
                // 先頭が、Pending というシンクの答えで留まっています。変更レーン
                // （受理と効果のステップ）はその後ろで待つので、E2/E3/E4 のカットが、
                // キューに入った義務を追い越すことはありません。制御レーンは流れ続けます。
                // ProcessControl をご覧ください。
                return false;
            }

            if (_stalledAdmissions.Count > 0)
            {
                // 先頭だけの再試行で、受理の順序が保たれます。あとの足止め（と、メールボックスへの
                // 新しい提出はすべて）は、いちばん古いものの後ろで待ちます。フェンスより前の
                // 足止めはフェンスのメンバーで、吸い上げが続きます。
                if (ProcessSubmission(_stalledAdmissions.Peek()))
                {
                    _stalledAdmissions.Dequeue();
                }

                return true;
            }

            // 記録のフェンスは、専用の受理の凍結です（ADR 0015）。開く／閉じる吸い上げの
            // 間、新しい変更はメールボックスで待ちます。拒否ではなく、保持です。
            if (
                _recordingPhase == RecordingPhase.NotRecording
                || _recordingPhase == RecordingPhase.Active
            )
            {
                if (_mailbox.TryDequeueSubmission(out var submission))
                {
                    if (!ProcessSubmission(submission))
                    {
                        _stalledAdmissions.Enqueue(submission);
                    }

                    return true;
                }
            }

            if (_active == null && _admitted.Count > 0)
            {
                _active = _admitted.Dequeue();
                return true;
            }

            if (_active != null && StepActive())
            {
                return true;
            }

            return false;
        }

        private void CheckMonotonic()
        {
            var now = _options.MonotonicClock.Now;
            if (now < _lastMonotonic)
            {
                throw new KernelFaultException("The injected monotonic clock moved backwards.");
            }

            _lastMonotonic = now;
        }

        private bool DeadlinePassed(PumpBudget budget)
        {
            var now = _options.MonotonicClock.Now;
            if (now < _lastMonotonic)
            {
                throw new KernelFaultException("The injected monotonic clock moved backwards.");
            }

            _lastMonotonic = now;
            return now >= budget.Deadline;
        }

        private PumpReport BuildReport(int turns)
        {
            var awaitingCompletion =
                _active != null && _active.State == InteractionState.WaitingCompletion;
            // 3つの深さすべてについて、ロックの取得は1回です（以前はそれぞれ2回ずつ
            // 読んでいて、ポンプごとにロックの往復が6回ありました）。
            _mailbox.ReadDepths(
                out var controlDepth,
                out var publicationDepth,
                out var submissionDepth
            );
            // アダプターでブロックされたレーンがあると、キューに入った変更の仕事は
            // 処理できなくなります。報告が、それ以外だと主張することは決してありません。
            var workRemaining =
                controlDepth > 0
                || submissionDepth > 0
                || (
                    !_tornDown
                    && (
                        publicationDepth > 0
                        || _stalledAdmissions.Count > 0
                        || _committingEvidence.Count > 0
                        || _recordingEvidenceQueue.Count > 0
                        || _deferredSnapshots.Count > 0
                        || (
                            _recordingPhase != RecordingPhase.NotRecording
                            && _recordingPhase != RecordingPhase.Active
                        )
                        || (
                            _recordingPhase == RecordingPhase.Active
                            && _recordingCoordinator!.CloseRequested.HasValue
                        )
                        || (!awaitingCompletion && (_admitted.Count > 0 || _active != null))
                    )
                );
            return new PumpReport(
                turns,
                workRemaining,
                controlDepth,
                publicationDepth,
                submissionDepth,
                awaitingCompletion,
                awaitingFramePhase: null
            );
        }

        private bool ProcessSubmission(SubmissionMessage message)
        {
            var submission = message.Submission;
            if (_tornDown)
            {
                Reject(submission, RejectionReason.IncarnationMismatch);
                return true;
            }

            // このプリンシパルについて対象を解決します。登録されていないもの、解決できないもの、
            // 公開されていないものは、同じように答えます（guarantees.md §3.5）。
            if (
                !_options.TryResolveDomain(submission.Envelope.Principal, out var domain)
                || !TryResolveVisibleTarget(submission.Target, domain, out var record)
            )
            {
                Reject(submission, RejectionReason.TargetNotFound);
                return true;
            }

            if (
                !_capabilityContracts.TryGetValue(submission.Capability, out var descriptor)
                || !record.Availability.ContainsKey(submission.Capability)
            )
            {
                // 見えているノードに対する、宣言されていない、登録されていない、公開されて
                // いないケイパビリティは、1つのコードにまとまります（guarantees.md §3.5）。
                Reject(submission, RejectionReason.CapabilityUnavailable);
                return true;
            }

            if (_gated && !domain.Equals(_gateHolder))
            {
                if (submission.Envelope.Provenance == Provenance.HumanDirected)
                {
                    Emit(
                        EventKind.HumanIntentBlocked,
                        EventCausation.None,
                        request: submission.Request
                    );
                }

                Reject(submission, new RejectionReason("AdmissionGated"));
                return true;
            }

            // 記録を開くときのポリシーです（ADR 0015、guarantees.md §5.2）。厳密な記録では、
            // AuthorKey で解決できる対象が必要で、E2 の前に拒否されます。コーディネーターが
            // 証拠の答えを通してこの拒否を作ることはできません。
            if (
                (
                    _recordingPhase == RecordingPhase.Active
                    || _recordingPhase == RecordingPhase.ClosingDraining
                )
                && _recordingCoordinator!.AdmissionPolicy
                    == RecordingAdmissionPolicy.RefuseUnkeyedTargets
                && record.Registration.AuthorKey == null
            )
            {
                // ClosingDraining も含みます。フェンスのメンバーの継続は、閉じる間に受理され、
                // 成果物のメンバーでもあります。
                Reject(submission, new RejectionReason("UnkeyedTarget"));
                return true;
            }

            CanonicalInvocation canonical;
            try
            {
                canonical = InvocationCanonicalizer.Canonicalize(
                    submission.Capability,
                    new ResolvedTarget(record.Reference, record.Registration.AuthorKey),
                    submission.Payload,
                    descriptor.Arguments,
                    _options.RedactionKey
                );
            }
            catch (ArgumentException)
            {
                Reject(submission, new RejectionReason("MalformedArguments"));
                return true;
            }

            // （incarnation、RequestId）による重複判定です。フィンガープリントの検証付きです。
            if (_recoveryIndex.TryGetPending(submission.Request, out var pendingEntry))
            {
                if (pendingEntry.Fingerprint.Equals(canonical.Fingerprint))
                {
                    submission.Observer?.OnAccepted(submission.Request);
                }
                else
                {
                    Reject(submission, RejectionReason.RequestIdConflict);
                }

                return true;
            }

            if (_recoveryIndex.TryGetTerminal(submission.Request, out var terminalEntry))
            {
                if (terminalEntry.Fingerprint.Equals(canonical.Fingerprint))
                {
                    submission.Observer?.OnAccepted(submission.Request);
                }
                else
                {
                    Reject(submission, RejectionReason.RequestIdConflict);
                }

                return true;
            }

            if (_recoveryIndex.AtCapacity)
            {
                Reject(submission, RejectionReason.CapacityExhausted);
                return true;
            }

            var resolvedTarget = new ResolvedTarget(
                record.Reference,
                record.Registration.AuthorKey
            );
            var invocation = new CapabilityInvocation(
                submission.Capability,
                submission.Target,
                canonical.Arguments
            );
            var order = new LogicalOrder(_logicalOrderCounter + 1);
            if (!_coordinatorIsNoOp)
            {
                // ここで射影が投げることはありません。Canonicalize が、上で同じペイロードを
                // 同じスキーマに対して検証済みだからです。
                var recorded = InvocationCanonicalizer.Project(
                    submission.Capability,
                    submission.Payload,
                    descriptor.Arguments,
                    _options.RedactionKey
                );
                switch (
                    _coordinator.PrepareAdmissionEvidence(
                        new AdmissionEvidence(
                            submission.Request,
                            order,
                            canonical.Fingerprint,
                            invocation,
                            recorded,
                            resolvedTarget,
                            submission.Envelope
                        )
                    )
                )
                {
                    case EvidenceReadiness.Pending:
                        // 呼び出し側がメッセージを留めます。先頭から再試行されます。
                        return false;
                    case EvidenceReadiness.Fault:
                        Reject(submission, new RejectionReason("EvidenceUnavailable"));
                        return true;
                }
            }

            _logicalOrderCounter++;
            _recoveryIndex.RegisterPending(
                submission.Request,
                canonical.Fingerprint,
                submission.Envelope.Principal,
                order
            );
            var interaction = new Interaction(
                submission.Request,
                order,
                canonical.Fingerprint,
                invocation,
                submission.Payload,
                submission.Envelope,
                domain,
                record.Reference,
                descriptor
            );
            if (message.CancelRequested)
            {
                // この受理が E2 の Pending で止まっている間に届いたキャンセルは、通常の
                // BeforeEffect のキャンセルとして扱います。
                interaction.CancellationRequested = true;
                interaction.CancelRequestedOrder = order;
            }

            _admitted.Enqueue(interaction);
            PublishStatus();
            submission.Observer?.OnAccepted(submission.Request);
            Emit(
                EventKind.Admitted,
                CausationOf(submission.Envelope),
                request: submission.Request,
                order: order
            );
            return true;
        }

        private void Reject(IntentSubmission submission, RejectionReason reason)
        {
            submission.Observer?.OnRejected(submission.Request, reason);
        }

        private bool TryResolveVisibleTarget(
            TargetReference target,
            SecurityDomainId domain,
            out NodeRecord record
        )
        {
            var resolved =
                target.Kind == TargetReferenceKind.AuthorKey
                    ? _nodeStore.TryResolveByKey(target.Key, out record)
                    : _nodeStore.TryResolveLive(target.Node, out record);
            if (!resolved)
            {
                record = null!;
                return false;
            }

            if (!record.Registration.Exposure.IsVisibleTo(domain))
            {
                record = null!;
                return false;
            }

            return true;
        }

        private static EventCausation CausationOf(IdentityEnvelope envelope)
        {
            var continuation = envelope.Causality.Continuation;
            return continuation.HasValue
                ? EventCausation.OfRequest(continuation.Value.ParentRequestId)
                : EventCausation.None;
        }

        private bool StepActive()
        {
            var interaction = _active!;
            switch (interaction.State)
            {
                case InteractionState.Validating:
                    return StepValidating(interaction);
                case InteractionState.Invoking:
                    return StepInvoking(interaction);
                case InteractionState.WaitingCompletion:
                    return StepWaitingCompletion(interaction);
                case InteractionState.Observing:
                    return StepObserving(interaction);
                case InteractionState.CommittingEvidence:
                    return TryCommitEvidence(interaction);
                default:
                    return false;
            }
        }

        private bool StepValidating(Interaction interaction)
        {
            if (interaction.CancellationRequested)
            {
                Terminate(interaction, TerminalDetails.Cancelled(CancellationPhase.BeforeEffect));
                return true;
            }

            // 解決し直します。キューに入っている間にノードが変わっているかもしれないからです。
            if (
                !_nodeStore.TryResolveLive(interaction.Target, out var record)
                || !record.Registration.Exposure.IsVisibleTo(interaction.Domain)
            )
            {
                Terminate(interaction, TerminalDetails.Rejected(RejectionReason.TargetNotFound));
                return true;
            }

            if (
                !record.Availability.TryGetValue(interaction.Descriptor.Contract, out var available)
                || !available
            )
            {
                Terminate(
                    interaction,
                    TerminalDetails.Rejected(RejectionReason.CapabilityUnavailable)
                );
                return true;
            }

            if (interaction.Descriptor.Precondition != null)
            {
                var reader = PinReader(interaction.Domain);
                var result = PredicateEvaluator.Evaluate(
                    interaction.Descriptor.Precondition,
                    reader,
                    PredicateStructuralBounds.Default
                );
                if (result.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    Terminate(
                        interaction,
                        TerminalDetails.Rejected(RejectionReason.PreconditionFailed)
                    );
                    return true;
                }
            }

            interaction.State = InteractionState.Invoking;
            Emit(
                EventKind.StateTransition,
                EventCausation.OfRequest(interaction.Request),
                request: interaction.Request,
                order: interaction.Order,
                detailCode: "Invoking"
            );
            return true;
        }

        private bool StepInvoking(Interaction interaction)
        {
            if (interaction.CancellationRequested)
            {
                Terminate(interaction, TerminalDetails.Cancelled(CancellationPhase.BeforeEffect));
                return true;
            }

            switch (
                _coordinator.PrepareEffectPermit(
                    new PermitEvidence(interaction.Request, interaction.Order, _nodeStore.Revision)
                )
            )
            {
                case EvidenceReadiness.Pending:
                    return false;
                case EvidenceReadiness.Fault:
                    // 効果より前の証拠の失敗です（guarantees.md §3.1）。
                    Terminate(
                        interaction,
                        TerminalDetails.Faulted(
                            FaultCode.EvidenceUnavailable,
                            effectPermitted: false,
                            effectStarted: false
                        )
                    );
                    return true;
            }

            var permit = new EffectPermitToken(interaction.Request, Incarnation, ++_nonceCounter);
            interaction.Permit = permit;
            interaction.EffectPermitted = true;
            Emit(
                EventKind.EffectPermitted,
                EventCausation.OfRequest(interaction.Request),
                request: interaction.Request,
                order: interaction.Order
            );

            EffectAdoption adoption;
            _executingEffect = true;
            try
            {
                adoption = _executor!.Execute(
                    new EffectRequest(
                        interaction.Invocation,
                        interaction.Payload!,
                        interaction.Target,
                        permit,
                        interaction.Descriptor.CompletionProfile
                    )
                );
            }
            catch (Exception)
            {
                // 例外が投げられただけでは、引き受けの前に効果がないというルールが守られたとは
                // 証明できません。効果があったかもしれないので、伏せられた安定したコードです
                // （kernel-execution.md §5）。
                interaction.EffectStarted = true;
                Terminate(
                    interaction,
                    TerminalDetails.Faulted(
                        new FaultCode("ExecutorFault"),
                        effectPermitted: true,
                        effectStarted: true
                    )
                );
                return true;
            }
            finally
            {
                _executingEffect = false;
            }

            if (!adoption.IsAdopted)
            {
                Terminate(
                    interaction,
                    TerminalDetails.Faulted(
                        adoption.RefusalCode,
                        effectPermitted: true,
                        effectStarted: false
                    )
                );
                return true;
            }

            interaction.EffectStarted = true;
            interaction.State = InteractionState.WaitingCompletion;
            return true;
        }

        private bool StepWaitingCompletion(Interaction interaction)
        {
            // 変更後の基盤を取るのは、フェンスが本物になってからだけです。
            // AdapterAcknowledged では、完了がそれを意味することは決してありません（ADR 0010）。
            if (interaction.Completion != null && interaction.Fenced)
            {
                interaction.State = InteractionState.Observing;
                return true;
            }

            if (interaction.CancellationRequested && !interaction.CancellationDelivered)
            {
                interaction.CancellationDelivered = true;
                _executor!.RequestCancel(interaction.Permit!.Value);
                return true;
            }

            return false;
        }

        private bool StepObserving(Interaction interaction)
        {
            var completion = interaction.Completion!;
            switch (completion.Resolution.Kind)
            {
                case EffectResolutionKind.Faulted:
                    Terminate(
                        interaction,
                        TerminalDetails.Faulted(
                            completion.Resolution.FaultCode,
                            effectPermitted: true,
                            effectStarted: true
                        )
                    );
                    return true;

                case EffectResolutionKind.Cancelled:
                    Terminate(
                        interaction,
                        TerminalDetails.Cancelled(
                            completion.Resolution.CancellationPhase,
                            completion.Resolution.CancellationDisposition
                        )
                    );
                    return true;
            }

            // Succeeded です。変更後の基盤をピン留めし、それに対してコントラクトの
            // 事後条件を評価します（verification.md §2.1）。ピン留めした基盤に対する1回の
            // 評価です。監視型の事後条件は、後の項目で、フレームのフェンス付きの観測と
            // 一緒に来ます。
            if (interaction.Descriptor.Postcondition != null)
            {
                var reader = PinReader(_options.RecordDomain);
                var result = PredicateEvaluator.Evaluate(
                    interaction.Descriptor.Postcondition,
                    reader,
                    PredicateStructuralBounds.Default
                );
                switch (result.Outcome.Kind)
                {
                    case PredicateEvaluationKind.False:
                        Terminate(
                            interaction,
                            TerminalDetails.Faulted(
                                FaultCode.CompletionPostconditionNotSatisfied,
                                effectPermitted: true,
                                effectStarted: true,
                                postcondition: PostconditionResult.False
                            )
                        );
                        return true;
                    case PredicateEvaluationKind.Unevaluable:
                        Terminate(
                            interaction,
                            TerminalDetails.Faulted(
                                FaultCode.CompletionPostconditionNotSatisfied,
                                effectPermitted: true,
                                effectStarted: true,
                                postcondition: PostconditionResult.Unknown
                            )
                        );
                        return true;
                }
            }

            Terminate(
                interaction,
                TerminalDetails.Succeeded(
                    interaction.Descriptor.Postcondition != null
                        ? PostconditionResult.Satisfied
                        : (PostconditionResult?)null
                )
            );
            return true;
        }

        private void Terminate(Interaction interaction, TerminalDetails details)
        {
            // 本当の終端は、まず RecoveryIndex にコミットされます。記録の失敗で、
            // インタラクションの本当の結果が書き換わることは決してありません（guarantees.md §7）。
            _recoveryIndex.CommitTerminal(
                interaction.Request,
                details.Outcome,
                details.RejectionReason,
                _currentLogicalNow
            );
            PublishStatus();

            // 正確な変更後の基盤です（kernel-execution.md §5、ADR 0011）。終端の判断の時点で
            // 捕まえます。本当の終端がコミットされたあとなので、コーデックの失敗で悪くなるのは
            // 記録だけです。そして、終端の証拠がコミットされるまで保持されます。E4 はこれを
            // 使い、新しく実体化したものは決して使いません。
            CaptureAfterBasis(interaction);

            // 継続の約束は、ここで計算されます。証拠がコミットされる前です。しかも、
            // すべてか無かです。カーネルがすでに受理できないと分かっているリストは、
            // まるごと落とします。部分的に守られることは決してないので、E4 の約束と
            // 後の受理が食い違うことはありません（guarantees.md §5.8）。
            var continuations =
                details.Outcome == InteractionOutcome.Rejected
                    ? ValueArray<ContinuationRequest>.Empty
                    : interaction.Completion?.Continuations
                        ?? ValueArray<ContinuationRequest>.Empty;
            var commitments = ValueArray<ContinuationCommitment>.Empty;
            if (continuations.Count > 0)
            {
                var overLimit = continuations.Count > _options.MaxContinuationsPerParent;
                if (
                    overLimit || !TryComputeCommitments(interaction, continuations, out commitments)
                )
                {
                    Emit(
                        EventKind.TerminalCommitted,
                        EventCausation.OfRequest(interaction.Request),
                        request: interaction.Request,
                        detailCode: overLimit
                            ? "ContinuationLimitExceeded"
                            : "ContinuationCommitmentFailed"
                    );
                    continuations = ValueArray<ContinuationRequest>.Empty;
                    commitments = ValueArray<ContinuationCommitment>.Empty;
                }
            }

            CancellationEvidence? cancellation = null;
            if (details.CancellationPhase.HasValue)
            {
                // requested は、キャンセルのメッセージが処理されたときに捕まえたものです。
                // observed は、終端の判断です。キューの時点でのキャンセルでは、合法的に
                // requested == observed になります（ADR 0015）。
                var observed = new LogicalOrder(_logicalOrderCounter);
                cancellation = new CancellationEvidence(
                    interaction.CancelRequestedOrder ?? observed,
                    observed,
                    details.CancellationPhase.Value,
                    details.CancellationDisposition ?? PreEffectDisposition,
                    interaction.EffectPermitted,
                    interaction.EffectStarted
                );
            }

            // 一時的なペイロードの寿命は、終端で終わります
            // （kernel-execution.md §3）。
            interaction.Payload = null;
            interaction.PendingTerminal = new TerminalEvidence(
                interaction.Request,
                interaction.Order,
                details.Outcome,
                interaction.EffectPermitted,
                interaction.EffectStarted,
                details.RejectionReason,
                details.FaultCode,
                cancellation,
                details.Postcondition,
                details.Outcome == InteractionOutcome.Succeeded
                    ? interaction.Completion!.Resolution.CompletionEvidence
                    : null,
                _nodeStore.Revision,
                continuations,
                commitments
            );
            interaction.State = InteractionState.CommittingEvidence;
            if (!TryCommitEvidence(interaction) && !ReferenceEquals(_active, interaction))
            {
                _committingEvidence.Add(interaction);
            }
        }

        private bool TryCommitEvidence(Interaction interaction)
        {
            var answer = _coordinator.CommitTerminalEvidence(interaction.PendingTerminal!);
            if (answer == EvidenceReadiness.Pending)
            {
                return false;
            }

            if (answer == EvidenceReadiness.Fault)
            {
                // 失敗するのは記録だけです。終端はすでに立っています。
                Emit(
                    EventKind.TerminalCommitted,
                    EventCausation.OfRequest(interaction.Request),
                    request: interaction.Request,
                    order: interaction.Order,
                    detailCode: "RecordingCommitFault"
                );
            }

            FinishTerminal(interaction);
            return true;
        }

        private bool TryProgressCommitting()
        {
            for (var i = 0; i < _committingEvidence.Count; i++)
            {
                var interaction = _committingEvidence[i];
                if (TryCommitEvidence(interaction))
                {
                    // スワップして取り除く形です。留まったコミットの間での再試行の順序は
                    // 定められていません（要求をまたいだ証拠の混ざり合いは普通のことです。
                    // guarantees.md §6.2）。そして、これは決定的なままです。
                    var last = _committingEvidence.Count - 1;
                    _committingEvidence[i] = _committingEvidence[last];
                    _committingEvidence.RemoveAt(last);
                    return true;
                }
            }

            return false;
        }

        private void FinishTerminal(Interaction interaction)
        {
            // 終端の証拠に最終の答え（Ready か Fault）が出ました。保持していた変更後の
            // 基盤は解放されます。Pending の再試行では、保持したままになります。
            if (_afterBases.TryGetValue(interaction.Request, out var retainedBasis))
            {
                _afterBases.Remove(interaction.Request);
                _stateStore.Release(
                    _options.RecordDomain,
                    retainedBasis.Snapshot.ContentId,
                    LeaseOwner.OfRequest(interaction.Request)
                );
            }

            var evidence = interaction.PendingTerminal!;
            Emit(
                EventKind.TerminalCommitted,
                EventCausation.OfRequest(interaction.Request),
                request: interaction.Request,
                order: interaction.Order,
                detailCode: evidence.Outcome.ToString()
            );
            interaction.State = InteractionState.Terminal;
            if (ReferenceEquals(_active, interaction))
            {
                _active = null;
            }

            if (evidence.Continuations.Count > 0 && evidence.Outcome != InteractionOutcome.Rejected)
            {
                AdmitContinuations(interaction, evidence.Continuations);
            }
        }

        private bool TryComputeCommitments(
            Interaction parent,
            ValueArray<ContinuationRequest> continuations,
            out ValueArray<ContinuationCommitment> commitments
        )
        {
            commitments = ValueArray<ContinuationCommitment>.Empty;
            if (!_options.TryResolveDomain(parent.Envelope.Principal, out var domain))
            {
                return false;
            }

            var computed = new ContinuationCommitment[continuations.Count];
            var fingerprints = new SemanticFingerprint[continuations.Count];
            for (var ordinal = 0; ordinal < continuations.Count; ordinal++)
            {
                var continuation = continuations[ordinal];
                try
                {
                    if (
                        !TryResolveVisibleTarget(continuation.Target, domain, out var childRecord)
                        || !_capabilityContracts.TryGetValue(
                            continuation.Capability,
                            out var childDescriptor
                        )
                    )
                    {
                        return false;
                    }

                    fingerprints[ordinal] = InvocationCanonicalizer
                        .Canonicalize(
                            continuation.Capability,
                            new ResolvedTarget(
                                childRecord.Reference,
                                childRecord.Registration.AuthorKey
                            ),
                            continuation.Payload,
                            childDescriptor.Arguments,
                            _options.RedactionKey
                        )
                        .Fingerprint;
                }
                catch (ArgumentException)
                {
                    return false;
                }

                computed[ordinal] = new ContinuationCommitment(ordinal, fingerprints[ordinal]);
            }

            parent.CommittedChildFingerprints = fingerprints;
            commitments = ValueArray<ContinuationCommitment>.From(computed);
            return true;
        }

        private void AdmitContinuations(
            Interaction parent,
            ValueArray<ContinuationRequest> continuations
        )
        {
            // フィンガープリントは、終端の判断の時点で計算済みです（すべてか無かです）。
            // 約束が落とされた終端は継続を持たないので、それなしにここへ来るのは、
            // カーネルの不変条件への違反です。
            var fingerprints = parent.CommittedChildFingerprints!;
            for (var ordinal = 0; ordinal < continuations.Count; ordinal++)
            {
                var continuation = continuations[ordinal];
                // 親の LogicalOrder で、カーネルの名前空間にしています（インカーネーションの中で
                // 一意で短いものです）。呼び出し側が選んだ id から導くことは決してありません。
                // 呼び出し側が識別子の長さの上限を使い切ることはできませんし、この id での
                // 重複のヒットは、トレースされる衝突で、黙って飲み込まれるものではありません。
                var childRequest = new RequestId(
                    "continuation-"
                        + parent.Order.Value.ToString(CultureInfo.InvariantCulture)
                        + "-"
                        + ordinal.ToString(CultureInfo.InvariantCulture)
                );

                var childFingerprint = fingerprints[ordinal];
                var envelope = new IdentityEnvelope(
                    parent.Envelope.Principal,
                    parent.Envelope.Ingress,
                    Provenance.Automation,
                    Causality.OfContinuation(
                        new ContinuationLink(parent.Request, ordinal, childFingerprint)
                    )
                );
                var submission = new IntentSubmission(
                    childRequest,
                    continuation.Capability,
                    continuation.Target,
                    continuation.Payload,
                    envelope,
                    observer: null
                );
                var childMessage = new SubmissionMessage(submission, humanPriority: false);
                if (!ProcessSubmission(childMessage))
                {
                    // E2 の Pending で止まった子は、既存のどの足止めの後ろにも留まります。
                    // それらを上書きすることは決してありません。
                    _stalledAdmissions.Enqueue(childMessage);
                }
            }
        }

        private void ProcessControl(ControlMessage message)
        {
            if (_tornDown)
            {
                HandleControlAfterTeardown(message);
                return;
            }

            // 制御の操作は、証拠のカットを作ることがあります（完了経由の E4、E6/E8、
            // 閉じるフェンス）。キューに入った義務、とりわけ保留中のバリアは、それらより
            // 前に来なければいけません。ObservedExternal は、ため込んでいるメッセージ
            // そのもので、代わりにまとめられ続けます。この吸い上げのあとも先頭が留まった
            // ままの場合（スクリプト化された Pending のシンクだけです。v2.0 のファイル
            // ストアは同期的に答えます）は、完了の E4 に追い越されることがあります。
            // それが許せるのは、汚染についての意味上の権限が、区間の端点ではなく
            // 汚染された要求のリストにあるからです（guarantees.md §5.5）。そして、
            // 効果の最中のインタラクションは、必ずそのリストに入っています。
            if (!(message is ObservedExternalMessage))
            {
                DrainRecordingEvidence();
            }

            switch (message)
            {
                case CancelMessage cancel:
                    ProcessCancel(cancel.Request);
                    break;
                case FenceMessage fence:
                    ProcessFence(fence.Permit);
                    break;
                case CompletionMessage completion:
                    ProcessCompletion(completion.Completion);
                    break;
                case ObservedExternalMessage observed:
                    ProcessObservedExternal(observed.Report);
                    break;
                case RegistrationMessage registration:
                    ProcessRegistration(registration);
                    break;
                case ArmWaitMessage arm:
                    ProcessArmWait(arm);
                    break;
                case CancelWaitMessage cancelWait:
                    ResolveWait(cancelWait.Operation, PredicateResolution.Cancelled);
                    break;
                case AssertionMessage assertion:
                    ProcessAssertions(assertion.Batch);
                    break;
                case GateMessage gate:
                    _gated = gate.Acquire;
                    _gateHolder = gate.Acquire ? gate.Holder : default;
                    break;
                case SnapshotRequestMessage snapshotRequest:
                    ProcessSnapshotRequest(snapshotRequest);
                    break;
                case OpenRecordingMessage openRecording:
                    ProcessOpenRecording(openRecording);
                    break;
                case CloseRecordingMessage closeRecording:
                    ProcessCloseRecording(closeRecording);
                    break;
                case ReleaseSnapshotMessage release:
                    ReleasePinnedSnapshot(release.Operation);
                    break;
                case TeardownMessage:
                    ProcessTeardown();
                    break;
            }
        }

        private void ProcessSnapshotRequest(SnapshotRequestMessage message)
        {
            if (_tornDown)
            {
                message.Observer.OnRefused(message.Operation, "TornDown");
                return;
            }

            // 紐づけのないプリンシパル、登録されていないビュー、ファミリー／ドメインの不一致は、
            // 観測上は区別できません（存在を隠すためです。guarantees.md §3.5）。
            if (
                !_options.TryResolveDomain(message.Principal, out var domain)
                || !_viewContracts.TryGetValue(message.View, out var descriptor)
                || (descriptor.Family == ViewFamily.Record) != domain.Equals(_options.RecordDomain)
            )
            {
                message.Observer.OnRefused(message.Operation, "ViewUnavailable");
                return;
            }

            // より狭い要求は、登録されたコントラクトのスコープの中に収まらなければいけません。
            // 要求されたスコープは、コントラクト自身のものか、登録されていてドメインから
            // 見える、その子孫のどちらかです。未知のもの、見えないもの、コントラクトの外の
            // スコープは、すべて同じコードで答えます。子孫や存在を聞き出す窓口にはなりません。
            if (!IsRequestableScope(message.Scope, descriptor, domain))
            {
                message.Observer.OnRefused(message.Operation, "ViewUnavailable");
                return;
            }

            // 先送り中のピンと有効なピンは、合わせて上限で数えます。
            if (_pinnedSnapshots.Count + _deferredSnapshots.Count >= _options.MaxPinnedSnapshots)
            {
                message.Observer.OnRefused(message.Operation, "CapacityExhausted");
                return;
            }

            var effective = string.Equals(message.Scope, descriptor.Scope, StringComparison.Ordinal)
                ? descriptor
                : new ViewContractDescriptor(
                    descriptor.Contract,
                    descriptor.Family,
                    message.Scope,
                    descriptor.MaxNodes,
                    descriptor.MaxFieldBytes,
                    descriptor.IncludeKeylessNodes
                );
            var budget = new ObservationBudget(
                Math.Min(_pumpObservationBytesRemaining, _options.MaxMaterializationBytes),
                Math.Min(_pumpObservationNodesRemaining, _options.MaxMaterializationNodes)
            );
            var partialBudget =
                _pumpObservationBytesRemaining < _options.ObservationBudgetBytes
                || _pumpObservationNodesRemaining < _options.ObservationBudgetNodes;
            var result = ObservationProjector.Materialize(
                _nodeStore,
                _sourceTable,
                effective,
                domain,
                _currentLogicalNow,
                budget,
                _options.MaxObservationFieldBytes,
                _options.MaxCompletenessEntries,
                _projectionScratch
            );
            if (result.Truncated && partialBudget)
            {
                // ポンプの途中での予算の圧迫です。避けられたはずの切り捨てたスナップショットを
                // 渡すのではなく、新しいポンプの予算と新しいリビジョンに対して再開します
                // （observation-state.md §4、ADR 0011 の再開ポリシー）。
                _deferredSnapshots.Enqueue(message);
                return;
            }

            _pumpObservationBytesRemaining = Math.Max(
                0,
                _pumpObservationBytesRemaining - result.ApproximateBytes
            );
            _pumpObservationNodesRemaining = Math.Max(
                0,
                _pumpObservationNodesRemaining - result.Materialization.Nodes.Count
            );

            // コーデックがあるときは、通常のピン留めされたスナップショットは、操作のリースの
            // もとでアドレス付けされて保持されます。ないとき、またはキャッシュが blob を
            // 保持できないときは、スナップショットは正直にアドレスなしになります。
            var contentId = default(ContentId);
            if (_options.CanonicalStateCodec != null)
            {
                try
                {
                    var canonical = _options.CanonicalStateCodec.Encode(result.Materialization);
                    if (
                        _stateStore.TryPut(
                            domain,
                            canonical.Id,
                            result.Materialization,
                            canonical.Length
                        ) == PutAnswer.Retained
                    )
                    {
                        _stateStore.TryPin(domain, canonical.Id, LeaseOwner.Of(message.Operation));
                        contentId = canonical.Id;
                    }
                }
                catch (Exception)
                {
                    // 投げるコーデックで悪くなるのはアドレス付けだけで、読み取りは悪くなりません。
                    Emit(
                        EventKind.StateTransition,
                        EventCausation.None,
                        detailCode: "SnapshotUnaddressed"
                    );
                }
            }

            var pinned = new PinnedSnapshot(
                new ObservationSnapshot(
                    result.Materialization.Basis,
                    contentId,
                    result.Materialization.Completeness
                ),
                result.Materialization
            );
            _pinnedSnapshots[message.Operation] = pinned;
            message.Observer.OnPinned(message.Operation, pinned);
        }

        private void ReleasePinnedSnapshot(OperationId operation)
        {
            if (!_pinnedSnapshots.TryGetValue(operation, out var pinned))
            {
                return;
            }

            _pinnedSnapshots.Remove(operation);
            if (pinned.Snapshot.IsAddressed)
            {
                _stateStore.Release(
                    pinned.Snapshot.Basis.Domain,
                    pinned.Snapshot.ContentId,
                    LeaseOwner.Of(operation)
                );
            }
        }

        private RecordMaterialization MaterializeRecord(
            ViewContractDescriptor descriptor,
            ObservationBudget budget,
            out ProjectionResult projection
        )
        {
            projection = ObservationProjector.Materialize(
                _nodeStore,
                _sourceTable,
                descriptor,
                _options.RecordDomain,
                _currentLogicalNow,
                budget,
                _options.MaxObservationFieldBytes,
                _options.MaxCompletenessEntries,
                _projectionScratch
            );
            var canonical = _options.CanonicalStateCodec!.Encode(projection.Materialization);
            return new RecordMaterialization(
                new ObservationSnapshot(
                    projection.Materialization.Basis,
                    canonical.Id,
                    projection.Materialization.Completeness
                ),
                projection.Materialization,
                canonical
            );
        }

        private ObservationBudget MaterializationCeiling() =>
            new ObservationBudget(
                _options.MaxMaterializationBytes,
                _options.MaxMaterializationNodes
            );

        private ViewContractDescriptor KernelRecordDescriptor() =>
            new ViewContractDescriptor(
                _kernelView,
                ViewFamily.Record,
                ViewContractDescriptor.RootScope,
                _options.MaxMaterializationNodes,
                _options.MaxObservationFieldBytes,
                includeKeylessNodes: false
            );

        private ViewContractDescriptor AfterBasisDescriptor()
        {
            if (
                _recordingPhase != RecordingPhase.Active
                && _recordingPhase != RecordingPhase.ClosingDraining
            )
            {
                return KernelRecordDescriptor();
            }

            // 開くときの検証で、登録済みで Record ファミリーであることが分かっています。
            // 観測の窓口とまったく同じように、記録のスコープへ狭めます。
            var registered = _viewContracts[_recordingRequest!.RecordView];
            return string.Equals(
                _recordingRequest.Scope,
                registered.Scope,
                StringComparison.Ordinal
            )
                ? registered
                : new ViewContractDescriptor(
                    registered.Contract,
                    registered.Family,
                    _recordingRequest.Scope,
                    registered.MaxNodes,
                    registered.MaxFieldBytes,
                    registered.IncludeKeylessNodes
                );
        }

        private void CaptureAfterBasis(Interaction interaction)
        {
            if (
                _options.CanonicalStateCodec == null
                || _afterBases.ContainsKey(interaction.Request)
            )
            {
                return;
            }

            RecordMaterialization materialization;
            try
            {
                materialization = MaterializeRecord(
                    AfterBasisDescriptor(),
                    MaterializationCeiling(),
                    out _
                );
            }
            catch (Exception)
            {
                // 投げるコーデックは、記録側の失敗です。本当の終端はすでにコミットされて
                // 立っています。E4 の義務は、自分の経路で失敗します（guarantees.md §7）。
                // インタラクションが失敗することは決してありません。
                Emit(
                    EventKind.StateTransition,
                    EventCausation.OfRequest(interaction.Request),
                    request: interaction.Request,
                    detailCode: "AfterBasisUnavailable"
                );
                return;
            }

            _afterBases[interaction.Request] = materialization;

            // ベストエフォートのキャッシュ保持です。上の参照が権限を持ちます。格納が
            // 断られた場合は、blob がまだアドレスで共有できない、という意味でしかありません。
            if (
                _stateStore.TryPut(
                    _options.RecordDomain,
                    materialization.Canonical.Id,
                    materialization.Materialization,
                    materialization.Canonical.Length
                ) == PutAnswer.Retained
            )
            {
                _stateStore.TryPin(
                    _options.RecordDomain,
                    materialization.Canonical.Id,
                    LeaseOwner.OfRequest(interaction.Request)
                );
            }
        }

        private void NoteRevisionCause(LogicalOrder? cause)
        {
            _lastCauseRevision = _nodeStore.Revision.Value;
            _lastCause = cause;
        }

        private LogicalOrder? EffectWindowOrder() =>
            _active != null && _active.EffectStarted ? _active.Order : (LogicalOrder?)null;

        private void RunCheckpointFeed(PumpBudget budget)
        {
            if (_options.CanonicalStateCodec == null || DeadlinePassed(budget))
            {
                return;
            }

            var current = _nodeStore.Revision;
            if (current.Value == _timelineObservedRevision)
            {
                return;
            }

            if (_pumpObservationBytesRemaining <= 0 || _pumpObservationNodesRemaining <= 0)
            {
                // 一時的です。次のポンプの新しい予算に対して再試行します。
                _timelineGapPending = true;
                return;
            }

            RecordMaterialization materialization;
            ProjectionResult projection;
            try
            {
                materialization = MaterializeRecord(
                    KernelRecordDescriptor(),
                    new ObservationBudget(
                        Math.Min(_pumpObservationBytesRemaining, _options.MaxMaterializationBytes),
                        Math.Min(_pumpObservationNodesRemaining, _options.MaxMaterializationNodes)
                    ),
                    out projection
                );
            }
            catch (Exception)
            {
                // 投げるコーデックで失敗するのは診断レーンだけです。ギャップが記録され、
                // リビジョンは飛ばされます（このリビジョンでは恒久的です）。
                Emit(
                    EventKind.StateTransition,
                    EventCausation.None,
                    detailCode: "CheckpointUnavailable"
                );
                _timelineGapPending = true;
                _timelineObservedRevision = current.Value;
                return;
            }

            _pumpObservationBytesRemaining = Math.Max(
                0,
                _pumpObservationBytesRemaining - projection.ApproximateBytes
            );
            _pumpObservationNodesRemaining = Math.Max(
                0,
                _pumpObservationNodesRemaining - projection.Materialization.Nodes.Count
            );
            if (projection.Truncated)
            {
                // 残りのポンプの予算で実体化が途中で切れました。一時的です。
                _timelineGapPending = true;
                return;
            }

            // タイムラインは診断用です。格納が断られてもギャップを記録するだけで、
            // 証拠優先の追い出しが起きることは決してありません（observation-state.md §5.1）。
            if (
                _stateStore.TryPut(
                    _options.RecordDomain,
                    materialization.Canonical.Id,
                    materialization.Materialization,
                    materialization.Canonical.Length
                ) != PutAnswer.Retained
            )
            {
                _timelineGapPending = true;
                _timelineObservedRevision = current.Value;
                return;
            }

            _stateStore.TryPin(
                _options.RecordDomain,
                materialization.Canonical.Id,
                LeaseOwner.Timeline
            );

            // 因果のメタデータです（observation-state.md §8）。チェックポイントは、この正確な
            // リビジョンへの最新の前進について、記録された原因を引用します。ソースだけの
            // 前進と外部の前進は、何も引用しません（ADR 0009）。
            var causingOrder = _lastCauseRevision == current.Value ? _lastCause : null;
            if (
                !_timeline.Append(
                    new TimelineEntry(
                        current,
                        materialization.Canonical.Id,
                        causingOrder,
                        _timelineGapPending,
                        _currentLogicalNow,
                        _timelineSequence++
                    ),
                    materialization.Canonical.Length
                )
            )
            {
                // エントリを保持できませんでした（それ自体が保持の上限を超えています）。
                // このリビジョンでは恒久的で、ギャップは残ります。
                _timelineGapPending = true;
                _timelineObservedRevision = current.Value;
                return;
            }

            _timelineGapPending = false;
            _timelineObservedRevision = current.Value;
        }

        private bool IsRequestableScope(
            string requestedScope,
            ViewContractDescriptor descriptor,
            SecurityDomainId domain
        )
        {
            if (string.Equals(requestedScope, descriptor.Scope, StringComparison.Ordinal))
            {
                return true;
            }

            if (
                string.Equals(
                    requestedScope,
                    ViewContractDescriptor.RootScope,
                    StringComparison.Ordinal
                )
            )
            {
                // 'root' は、ルートでないコントラクトのスコープをどれも広げてしまいます。決して許可されません。
                return false;
            }

            return _nodeStore.TryResolveByKey(new AuthorKey(requestedScope), out var record)
                && record.Registration.Exposure.IsVisibleTo(domain)
                && ObservationProjector.IsInScope(_nodeStore, record, descriptor.Scope);
        }

        private void HandleControlAfterTeardown(ControlMessage message)
        {
            switch (message)
            {
                case RegistrationMessage registration:
                    registration.Observer?.OnCompleted(RegistrationReceipt.Failure("TornDown"));
                    break;
                case ArmWaitMessage arm:
                    arm.Observer.OnResolved(arm.Operation, PredicateResolution.Faulted);
                    break;
                case OpenRecordingMessage openRecording:
                    openRecording.Observer.OnOpenRefused(openRecording.Operation, "TornDown");
                    break;
                case CloseRecordingMessage closeRecording:
                    closeRecording.Observer.OnFailed(closeRecording.Operation, "TornDown");
                    break;
                case AssertionMessage assertion:
                {
                    var results = new List<PredicateEvaluationResult>();
                    foreach (var _ in assertion.Batch.Predicates)
                    {
                        results.Add(
                            new PredicateEvaluationResult(
                                PredicateEvaluationOutcome.Unevaluable(
                                    UnevaluableReason.Incompleteness
                                ),
                                ValueArray<ClauseEvaluation>.Empty
                            )
                        );
                    }

                    assertion.Batch.Observer.OnEvaluated(
                        ValueArray<PredicateEvaluationResult>.From(results)
                    );
                    break;
                }

                case FenceMessage fence:
                    EmitProtocolViolation(fence.Permit, "FenceRejected");
                    break;
                case CompletionMessage completion:
                    EmitProtocolViolation(completion.Completion.Permit, "CompletionRejected");
                    break;
                case SnapshotRequestMessage snapshotRequest:
                    snapshotRequest.Observer.OnRefused(snapshotRequest.Operation, "TornDown");
                    break;
            }
        }

        private void ProcessCancel(RequestId request)
        {
            if (_active != null && _active.Request.Equals(request))
            {
                _active.CancellationRequested = true;
                if (!_active.CancelRequestedOrder.HasValue)
                {
                    _active.CancelRequestedOrder = new LogicalOrder(_logicalOrderCounter);
                }

                if (
                    _active.State == InteractionState.Validating
                    || (_active.State == InteractionState.Invoking && !_active.EffectPermitted)
                )
                {
                    Terminate(_active, TerminalDetails.Cancelled(CancellationPhase.BeforeEffect));
                }

                return;
            }

            foreach (var queued in _admitted)
            {
                if (queued.Request.Equals(request))
                {
                    // キューに入ったインタラクションのキャンセルは、常に BeforeEffect です。
                    // Validating に届いたときに終端します。
                    queued.CancellationRequested = true;
                    if (!queued.CancelRequestedOrder.HasValue)
                    {
                        queued.CancelRequestedOrder = new LogicalOrder(_logicalOrderCounter);
                    }

                    return;
                }
            }

            // E2 の Pending で止まった提出も、キャンセルから見えます。証拠が飛んでいる
            // 間に、キャンセルの期間が黙って閉じてはいけません（guarantees.md §8）。
            foreach (var stalled in _stalledAdmissions)
            {
                if (stalled.Submission.Request.Equals(request))
                {
                    stalled.CancelRequested = true;
                    return;
                }
            }
        }

        private void ProcessFence(EffectPermitToken permit)
        {
            if (!IsLivePermit(permit) || _active!.Fenced)
            {
                EmitProtocolViolation(permit, "FenceRejected");
                return;
            }

            _active.Fenced = true;
            Emit(
                EventKind.EffectFenceReached,
                EventCausation.OfRequest(_active.Request),
                request: _active.Request,
                order: _active.Order
            );
        }

        private void ProcessCompletion(EffectCompletion completion)
        {
            if (!IsLivePermit(completion.Permit) || _active!.Completion != null)
            {
                EmitProtocolViolation(completion.Permit, "CompletionRejected");
                return;
            }

            // 成功した完了は、受理の時点で紐づいたプロファイルの証拠を持たなければ
            // いけません。標準のプロファイルでは、証拠の種類はプロファイル自身のものです
            // （adapter-conformance.md §3-§4）。それ以外はプロトコル違反で、状態の
            // 変更には決してなりません。
            if (completion.Resolution.Kind == EffectResolutionKind.Succeeded)
            {
                var evidence = completion.Resolution.CompletionEvidence;
                if (
                    !evidence.Profile.Equals(_active.Descriptor.CompletionProfile)
                    || (
                        IsStandardProfile(evidence.Profile)
                        && evidence.Kind.Value != evidence.Profile.Id.Value
                    )
                )
                {
                    EmitProtocolViolation(completion.Permit, "CompletionRejected");
                    return;
                }
            }

            _active.Completion = completion;
            if (FenceEntailedBy(_active.Descriptor.CompletionProfile))
            {
                _active.Fenced = true;
            }
        }

        private static bool FenceEntailedBy(CompletionProfileRef profile)
        {
            var id = profile.Id.Value;
            return id == "Applied" || id == "FrameCommitted" || id == "PostconditionSatisfied";
        }

        private static bool IsStandardProfile(CompletionProfileRef profile)
        {
            var id = profile.Id.Value;
            return id == "Applied"
                || id == "FrameCommitted"
                || id == "PostconditionSatisfied"
                || id == "AdapterAcknowledged";
        }

        private bool IsLivePermit(EffectPermitToken permit)
        {
            return !_tornDown
                && _active != null
                && _active.Permit.HasValue
                && _active.Permit.Value.Equals(permit)
                && permit.Incarnation.Equals(Incarnation);
        }

        private void EmitProtocolViolation(EffectPermitToken permit, string detail)
        {
            Emit(
                EventKind.StateTransition,
                permit.IsDefault ? EventCausation.None : EventCausation.OfRequest(permit.Request),
                detailCode: detail
            );
        }

        private void ProcessObservedExternal(ObservedExternalReport report)
        {
            var intersecting =
                _active != null
                && _active.EffectStarted
                && _active.State != InteractionState.Terminal;
            if (intersecting)
            {
                _active!.Contaminated = true;
            }

            _nodeStore.AdvanceRevision(); // 外部の効果は、観測できる変更です
            NoteRevisionCause(null); // 外部です。引用できる受理の順序はありません（ADR 0009）
            Emit(
                intersecting ? EventKind.ContaminationObserved : new EventKind("ObservedExternal"),
                EventCausation.OfExternal(report.SourceHint),
                request: intersecting ? _active!.Request : (RequestId?)null,
                revision: _nodeStore.Revision
            );
            AccumulateExternalBarrier(
                report.SourceHint,
                intersecting ? _active!.Request : (RequestId?)null
            );
        }

        private void ProcessRegistration(RegistrationMessage message)
        {
            var revisionBefore = _nodeStore.Revision.Value;
            RegistrationReceipt receipt;
            switch (message.Kind)
            {
                case RegistrationMessage.Operation.Register:
                    try
                    {
                        var reference = _nodeStore.Register(message.Registration!);
                        receipt = RegistrationReceipt.Success(reference);
                    }
                    catch (ArgumentException)
                    {
                        receipt = RegistrationReceipt.Failure("DuplicateAuthorKey");
                    }

                    break;
                case RegistrationMessage.Operation.Unregister:
                    receipt = _nodeStore.TryUnregister(message.Node)
                        ? RegistrationReceipt.Success(null)
                        : RegistrationReceipt.Failure("UnknownNode");
                    break;
                case RegistrationMessage.Operation.UpdateAttributes:
                    receipt = _nodeStore.TryUpdateAttributes(message.Node, message.Updates!.Value)
                        ? RegistrationReceipt.Success(null)
                        : RegistrationReceipt.Failure("UpdateRefused");
                    break;
                default:
                    receipt = _nodeStore.TrySetAvailability(
                        message.Node,
                        message.Capability,
                        message.Available
                    )
                        ? RegistrationReceipt.Success(null)
                        : RegistrationReceipt.Failure("UnknownCapability");
                    break;
            }

            if (_nodeStore.Revision.Value != revisionBefore)
            {
                // 効果の期間の中でのレジストリの変更は、そのインタラクション自身の変更です。
                // 外では、引用できる受理の順序はありません。
                NoteRevisionCause(EffectWindowOrder());
            }

            message.Observer?.OnCompleted(receipt);
        }

        private void ProcessArmWait(ArmWaitMessage message)
        {
            if (
                _waits.Count >= _options.MaxArmedWaits
                || !_predicateContracts.TryGetValue(message.Predicate, out var definition)
                || !_options.TryResolveDomain(message.Principal, out var domain)
            )
            {
                message.Observer.OnResolved(message.Operation, PredicateResolution.Faulted);
                return;
            }

            Emit(EventKind.PredicateArmed, EventCausation.None, operation: message.Operation);
            var recordedArm = RecordWaitArmed(message.Operation, message.Predicate, definition);
            var entry = new WaitEntry(
                message.Operation,
                message.Predicate,
                definition,
                domain,
                message.TimeoutAtLogicalTime,
                message.Observer,
                recordedArm
            );
            var result = PredicateEvaluator.Evaluate(
                definition,
                PinReader(domain),
                PredicateStructuralBounds.Default
            );
            if (result.Outcome.Kind == PredicateEvaluationKind.Satisfied)
            {
                RecordWaitResolved(
                    message.Operation,
                    PredicateResolution.Satisfied,
                    recordedArm,
                    definition
                );
                Emit(
                    EventKind.PredicateResolved,
                    EventCausation.None,
                    operation: message.Operation
                );
                message.Observer.OnResolved(message.Operation, PredicateResolution.Satisfied);
                return;
            }

            // すでに過ぎた期限でセットされた待機は、すぐに解決します。それを保存すると、
            // アイドルなカーネルでオブザーバーが未解決のままになってしまいます。
            if (message.TimeoutAtLogicalTime <= _currentLogicalNow)
            {
                RecordWaitResolved(
                    message.Operation,
                    PredicateResolution.TimedOut,
                    recordedArm,
                    definition
                );
                Emit(
                    EventKind.PredicateResolved,
                    EventCausation.None,
                    operation: message.Operation
                );
                message.Observer.OnResolved(message.Operation, PredicateResolution.TimedOut);
                return;
            }

            _waits.Add(message.Operation, entry);
            _waitDeadlines.Add(message.Operation, message.TimeoutAtLogicalTime);
        }

        private bool RecordWaitArmed(
            OperationId operation,
            PredicateContractRef predicate,
            PredicateDefinition definition
        )
        {
            // E6 が成果物に関わるのは Active の間だけです（ADR 0015 の状態表）。
            // フェンスの間にセットされた待機は、成果物の証拠なしに解決します。
            if (_recordingPhase != RecordingPhase.Active)
            {
                return false;
            }

            // オペランドの値は記録されません。待機がセットするのは登録済みのコントラクト
            // だけで、E1 がその定義をピン留めします。ダイジェストがそれを識別します
            // （ADR 0015）。今日の制御の窓口が表せる待機はすべて、ルートが原因です。
            // 継続が原因のセットの API があれば、そのつながりを持つことになります。
            var operands = PredicateCanonicalizer.DigestOf(definition);
            return OfferRecordingEvidence(
                    new WaitArmedEvidence(
                        operation,
                        predicate,
                        operands,
                        PredicateCanonicalizer.FingerprintOf(predicate, operands),
                        Causality.Root(),
                        new ViewSequence(_recordingViewSequence++)
                    )
                ) != EvidenceReadiness.Fault;
        }

        private void RecordWaitResolved(
            OperationId operation,
            PredicateResolution resolution,
            bool recordedArm,
            PredicateDefinition definition
        )
        {
            if (
                !recordedArm
                || (
                    _recordingPhase != RecordingPhase.Active
                    && _recordingPhase != RecordingPhase.ClosingDraining
                )
            )
            {
                return;
            }

            if (
                !RecordObservation.TryMaterializeView(
                    _recordingRequest!.RecordView,
                    _recordingRequest.Scope,
                    null,
                    out var witness,
                    out _
                )
            )
            {
                DegradeRecording(IncompleteReason.SinkFault);
                return;
            }

            if (resolution == PredicateResolution.Satisfied)
            {
                // 再生では、Satisfied の解決をこの証人に対して再評価し、真になることを
                // 要求します（guarantees.md §5.6）。レコードの射影が再現できない満たされ方
                // （述語が、エージェントには見えるがレコードでは隠れた材料に触れた場合）は、
                // 再生できない組を黙って記録するのではなく、劣化させることで成果物を
                // 正直なものにします。
                var confirmation = PredicateEvaluator.Evaluate(
                    definition,
                    new MaterializationLookup(witness!.Materialization),
                    PredicateStructuralBounds.Default
                );
                if (confirmation.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    DegradeRecording(new IncompleteReason("RecordExposure"));
                }
            }

            if (RecordObservation.TryLease(witness!, _recordingOperation) != LeaseAnswer.Retained)
            {
                DegradeRecording(IncompleteReason.SizeLimit);
                return;
            }

            OfferRecordingEvidence(
                new WaitResolvedEvidence(
                    operation,
                    resolution,
                    witness!,
                    new ViewSequence(_recordingViewSequence++)
                )
            );
        }

        private void ResolveWait(OperationId operation, PredicateResolution resolution)
        {
            if (_waits.TryGetValue(operation, out var entry))
            {
                _waits.Remove(operation);
                _waitDeadlines.Remove(operation);
                RecordWaitResolved(operation, resolution, entry.RecordedArm, entry.Definition);
                Emit(EventKind.PredicateResolved, EventCausation.None, operation: operation);
                entry.Observer.OnResolved(operation, resolution);
            }
        }

        private void ResolveTimedOutWaits()
        {
            // 取り出して解決する形は、イテレーションに対して安全です（無効化される
            // ディクショナリの列挙がありません）。そして決定的です。期限の順で、
            // 同点のときはセットした順です。
            while (_waitDeadlines.TryPopExpired(_currentLogicalNow, out var operation))
            {
                ResolveWait(operation, PredicateResolution.TimedOut);
            }
        }

        private void ReevaluateWaitsIfRevisionAdvanced()
        {
            var revision = _nodeStore.Revision.Value;
            if (revision == _lastWaitEvaluationRevision || _waits.Count == 0)
            {
                _lastWaitEvaluationRevision = revision;
                return;
            }

            _lastWaitEvaluationRevision = revision;

            // ドメインごとに評価の読み取りは1つで、そのドメインのすべての待機で共有します
            // （performance-track finding A3）。サンプリングされるソースがないとき、実体化は
            // リビジョンの純粋な関数なので、読み取りは交換できます。バッチのアサーションの
            // 経路は、ずっとこのやり方でした。サンプリングされるソースを公開するドメインでは、
            // 待機ごとに新しい読み取りを保ちます（observation-state.md §7。サンプリングされる
            // ソースは実体化の時点で読まれます）。以前の振る舞いそのままです。
            Dictionary<SecurityDomainId, MaterializationLookup>? sharedReaders = null;
            List<OperationId>? satisfied = null;
            foreach (var pair in _waits)
            {
                var result = PredicateEvaluator.Evaluate(
                    pair.Value.Definition,
                    WaitEvaluationReader(pair.Value.Domain, ref sharedReaders),
                    PredicateStructuralBounds.Default
                );
                if (result.Outcome.Kind == PredicateEvaluationKind.Satisfied)
                {
                    (satisfied ??= new List<OperationId>()).Add(pair.Key);
                }
                else if (pair.Value.RecordedArm && _recordingPhase == RecordingPhase.Active)
                {
                    // TimelineTrack です。記録された待機の、満たされなかったポーリングは、
                    // 落としてよい診断情報です。差し出されるだけで、義務にはなりません。
                    _recordingCoordinator!.OfferWaitPoll(
                        new WaitPollEvidence(
                            pair.Key,
                            pair.Value.Predicate,
                            new SourceRevision(revision)
                        )
                    );
                }
            }

            if (satisfied != null)
            {
                foreach (var operation in satisfied)
                {
                    ResolveWait(operation, PredicateResolution.Satisfied);
                }
            }
        }

        private MaterializationLookup WaitEvaluationReader(
            SecurityDomainId domain,
            ref Dictionary<SecurityDomainId, MaterializationLookup>? sharedReaders
        )
        {
            var sampledExposed = domain.Equals(_options.RecordDomain)
                ? _sampledVisibleToRecord
                : _sampledVisibleToAgent;
            if (sampledExposed)
            {
                return PinReader(domain);
            }

            sharedReaders ??= new Dictionary<SecurityDomainId, MaterializationLookup>();
            if (!sharedReaders.TryGetValue(domain, out var reader))
            {
                reader = PinReader(domain);
                sharedReaders.Add(domain, reader);
            }

            return reader;
        }

        private void ProcessAssertions(AssertionBatch batch)
        {
            var results = new List<PredicateEvaluationResult>();
            if (!_options.TryResolveDomain(batch.Principal, out var domain))
            {
                foreach (var _ in batch.Predicates)
                {
                    results.Add(
                        new PredicateEvaluationResult(
                            PredicateEvaluationOutcome.Unevaluable(UnevaluableReason.OutOfScope),
                            ValueArray<ClauseEvaluation>.Empty
                        )
                    );
                }
            }
            else if (_recordingPhase == RecordingPhase.Active && !batch.DiagnosticOnly)
            {
                ProcessRecordedAssertions(batch, results);
            }
            else
            {
                // バッチ全体で、ピン留めされた読み取りは1つです（verification.md §3.2）。
                var reader = PinReader(domain);
                foreach (var predicate in batch.Predicates)
                {
                    if (!_predicateContracts.TryGetValue(predicate, out var definition))
                    {
                        results.Add(
                            new PredicateEvaluationResult(
                                PredicateEvaluationOutcome.Unevaluable(
                                    UnevaluableReason.UnsupportedContract
                                ),
                                ValueArray<ClauseEvaluation>.Empty
                            )
                        );
                        continue;
                    }

                    results.Add(
                        PredicateEvaluator.Evaluate(
                            definition,
                            reader,
                            PredicateStructuralBounds.Default
                        )
                    );
                    Emit(EventKind.AssertionEvaluated, EventCausation.None);
                }
            }

            batch.Observer.OnEvaluated(ValueArray<PredicateEvaluationResult>.From(results));
        }

        private void ProcessRecordedAssertions(
            AssertionBatch batch,
            List<PredicateEvaluationResult> results
        )
        {
            if (
                !RecordObservation.TryMaterializeView(
                    _recordingRequest!.RecordView,
                    _recordingRequest.Scope,
                    null,
                    out var snapshot,
                    out _
                )
            )
            {
                snapshot = null;
            }

            if (snapshot == null)
            {
                // 射影が使えません。バッチは拒否され、記録は劣化します。レコードビューは
                // 開くときに固定されているので、これは本当のインフラの破損です。E6b の
                // 証人の経路が SinkFault として扱うのと同じ信号です。
                foreach (var _ in batch.Predicates)
                {
                    results.Add(
                        new PredicateEvaluationResult(
                            PredicateEvaluationOutcome.Unevaluable(
                                new UnevaluableReason("EvidenceUnavailable")
                            ),
                            ValueArray<ClauseEvaluation>.Empty
                        )
                    );
                }

                DegradeRecording(IncompleteReason.SinkFault);
                return;
            }

            var lookup = new ExposureTrackingLookup(
                new MaterializationLookup(snapshot.Materialization)
            );
            foreach (var predicate in batch.Predicates)
            {
                if (!_predicateContracts.TryGetValue(predicate, out var definition))
                {
                    results.Add(
                        new PredicateEvaluationResult(
                            PredicateEvaluationOutcome.Unevaluable(
                                UnevaluableReason.UnsupportedContract
                            ),
                            ValueArray<ClauseEvaluation>.Empty
                        )
                    );
                    continue;
                }

                lookup.ResetExposure();
                var result = PredicateEvaluator.Evaluate(
                    definition,
                    lookup,
                    PredicateStructuralBounds.Default
                );
                if (lookup.OutOfScopeReferenced)
                {
                    // 述語が、レコードビューの公開範囲の外にある材料を参照しています。
                    // 専用のエラーで拒否されます。レコード公開へのオプトインが、アサーションの
                    // 証拠を通して迂回されることは決してありません（§3.3）。伏せられた参照と、
                    // 秘密のオペランドの結果は、記録できるままです。レコードビューが伏せた
                    // 箇所の印を持っているので、再生でそれらが再現されます。
                    results.Add(
                        new PredicateEvaluationResult(
                            PredicateEvaluationOutcome.Unevaluable(
                                new UnevaluableReason("RecordExposure")
                            ),
                            ValueArray<ClauseEvaluation>.Empty
                        )
                    );
                    Emit(
                        EventKind.AssertionEvaluated,
                        EventCausation.None,
                        detailCode: "RecordExposureRefused"
                    );
                    continue;
                }

                results.Add(result);
                Emit(EventKind.AssertionEvaluated, EventCausation.None);
                if (
                    RecordObservation.TryLease(snapshot, _recordingOperation)
                    != LeaseAnswer.Retained
                )
                {
                    // 答えはすでに呼び出し側に届いています。その E8 がないまま成果物が
                    // 黙ってそれを省略するのではなく、劣化しなければいけません。
                    DegradeRecording(IncompleteReason.SizeLimit);
                    continue;
                }

                OfferRecordingEvidence(
                    new AssertionEvidence(
                        predicate,
                        PredicateCanonicalizer.DigestOf(definition),
                        _options.RecordDomain,
                        BootstrapStateSourceTableVersion,
                        snapshot,
                        result.Clauses,
                        result.Outcome
                    )
                );
            }
        }

        private void ProcessOpenRecording(OpenRecordingMessage message)
        {
            if (_tornDown)
            {
                message.Observer.OnOpenRefused(message.Operation, "TornDown");
                return;
            }

            if (_recordingCoordinator == null)
            {
                message.Observer.OnOpenRefused(message.Operation, "NoRecordingCoordinator");
                return;
            }

            if (_options.CanonicalStateCodec == null)
            {
                // 状態をアドレス付けできないランタイムは、記録を支えられません
                // （observation-state.md §5.1）。正直な拒否で、仮のものは決して作りません。
                message.Observer.OnOpenRefused(message.Operation, "CodecUnavailable");
                return;
            }

            if (_recordingPhase != RecordingPhase.NotRecording)
            {
                message.Observer.OnOpenRefused(message.Operation, "AlreadyRecording");
                return;
            }

            _recordingOperation = message.Operation;
            _recordingObserver = message.Observer;
            _recordingRequest = message.Request;
            _recordingPhase = RecordingPhase.OpeningDraining;
        }

        private void ProcessCloseRecording(CloseRecordingMessage message)
        {
            if (
                _recordingPhase != RecordingPhase.Active
                || !message.Operation.Equals(_recordingOperation)
            )
            {
                message.Observer.OnFailed(message.Operation, "NotRecording");
                return;
            }

            _recordingObserver = message.Observer;
            BeginRecordingClose(RecordingCloseReason.Completed);
        }

        private void BeginRecordingClose(RecordingCloseReason reason)
        {
            _pendingCloseReason = reason;
            _recordingPhase = RecordingPhase.ClosingDraining;
        }

        private void AccumulateExternalBarrier(string sourceHint, RequestId? contaminated)
        {
            // E5 が成果物に関わるのは Active の間だけです（ADR 0015 の状態表）。
            // フェンスの間は公開が凍結され、ObservedExternal の報告は、まだ固定されていない
            // 基盤／最終のスナップショットを動かすだけです。
            if (_recordingPhase != RecordingPhase.Active)
            {
                return;
            }

            // キューの末尾のバリアにまとめます。最初の変更がその名前になり、リビジョンは
            // 最新の検出を追い、汚染された集合は和集合になります。2つの変更の間に証拠が
            // 混ざると、新しいバリアが始まります。区間が、別のカットを誤ってまたいでは
            // いけません。
            PendingBarrier barrier;
            if (
                _recordingEvidenceQueue.Count > 0
                && _recordingEvidenceQueue[_recordingEvidenceQueue.Count - 1] is PendingBarrier tail
            )
            {
                barrier = tail;
            }
            else
            {
                barrier = new PendingBarrier(sourceHint);
                _recordingEvidenceQueue.Add(barrier);
            }

            barrier.Revision = _nodeStore.Revision;
            if (contaminated.HasValue && !barrier.Contaminated.Contains(contaminated.Value))
            {
                barrier.Contaminated.Add(contaminated.Value);
            }
        }

        private EvidenceReadiness CommitRecordingEvidence(object evidence)
        {
            switch (evidence)
            {
                case WaitArmedEvidence armed:
                    return _recordingCoordinator!.CommitWaitArmed(armed);
                case WaitResolvedEvidence resolved:
                    return _recordingCoordinator!.CommitWaitResolved(resolved);
                default:
                    return _recordingCoordinator!.CommitAssertionEvidence(
                        (AssertionEvidence)evidence
                    );
            }
        }

        private EvidenceReadiness OfferRecordingEvidence(object evidence)
        {
            if (_recordingEvidenceQueue.Count > 0)
            {
                // 前の義務（保留中のバリアかもしれません）が、この義務より前に来ます。
                // キューを飛ばすと、因果的にあとに続く証拠より前にカットが来てしまいます。
                _recordingEvidenceQueue.Add(evidence);
                return EvidenceReadiness.Pending;
            }

            var answer = CommitRecordingEvidence(evidence);
            if (answer == EvidenceReadiness.Pending)
            {
                // 留められて、後のターンで再試行されます（ADR 0015）。一時的なシンクの圧迫で
                // 悪くなるのは遅さだけで、成果物は悪くなりません。Fault ではカーネルの行動は
                // 要りません。コーディネーターが自分で CloseRequested を上げます。
                _recordingEvidenceQueue.Add(evidence);
            }

            return answer;
        }

        private bool TryProgressRecordingEvidence()
        {
            if (_recordingEvidenceQueue.Count == 0)
            {
                return false;
            }

            var head = _recordingEvidenceQueue[0];
            EvidenceReadiness readiness;
            if (head is PendingBarrier barrier)
            {
                var answer = _recordingCoordinator!.CommitExternalMutation(
                    new BarrierEvidence(
                        barrier.Revision,
                        barrier.Hint,
                        ValueArray<RequestId>.From(barrier.Contaminated)
                    )
                );
                if (answer.RequestedClose.HasValue)
                {
                    // 処分はすぐに有効で、準備の側とは独立です（ADR 0015）。すでに劣化して
                    // 閉じている最中では、最初の劣化の理由が立ちます。
                    if (_recordingPhase == RecordingPhase.Active)
                    {
                        BeginRecordingClose(
                            RecordingCloseReason.Incomplete(answer.RequestedClose.Value)
                        );
                    }
                    else if (
                        _recordingPhase == RecordingPhase.ClosingDraining
                        && _pendingCloseReason.IsCompleted
                    )
                    {
                        _pendingCloseReason = RecordingCloseReason.Incomplete(
                            answer.RequestedClose.Value
                        );
                    }
                }

                readiness = answer.Readiness;
            }
            else
            {
                readiness = CommitRecordingEvidence(head);
            }

            if (readiness == EvidenceReadiness.Pending)
            {
                // 先頭だけの再試行です。留まった先頭の後ろにあるものはコミットできないので、
                // ストリームの順序は作られた順序と一致します。
                return false;
            }

            _recordingEvidenceQueue.RemoveAt(0);
            if (readiness == EvidenceReadiness.Fault)
            {
                HandleRecordingEvidenceFault(head);
            }

            return true;
        }

        private void DrainRecordingEvidence()
        {
            while (TryProgressRecordingEvidence()) { }
        }

        private void HandleRecordingEvidenceFault(object evidence)
        {
            if (!(evidence is WaitArmedEvidence armed))
            {
                return;
            }

            if (_waits.TryGetValue(armed.Operation, out var entry))
            {
                entry.RecordedArm = false;
            }

            for (var i = _recordingEvidenceQueue.Count - 1; i >= 0; i--)
            {
                if (
                    _recordingEvidenceQueue[i] is WaitResolvedEvidence resolved
                    && resolved.Operation.Equals(armed.Operation)
                )
                {
                    _recordingEvidenceQueue.RemoveAt(i);
                }
            }
        }

        private void DegradeRecording(IncompleteReason reason)
        {
            if (_recordingPhase == RecordingPhase.Active)
            {
                BeginRecordingClose(RecordingCloseReason.Incomplete(reason));
            }
            else if (
                _recordingPhase == RecordingPhase.ClosingDraining
                && _pendingCloseReason.IsCompleted
            )
            {
                _pendingCloseReason = RecordingCloseReason.Incomplete(reason);
            }
        }

        private bool TryProgressRecordingLifecycle()
        {
            switch (_recordingPhase)
            {
                case RecordingPhase.Active:
                {
                    // コーディネーターの唯一の劣化チャンネルです（ADR 0015）。ターンの粒度で
                    // ポーリングするので、証拠のコールバックの中で上がった要求（E4 のシンクの
                    // 障害）が、このポンプで見えます。
                    var requested = _recordingCoordinator!.CloseRequested;
                    if (requested.HasValue)
                    {
                        BeginRecordingClose(RecordingCloseReason.Incomplete(requested.Value));
                        return true;
                    }

                    return false;
                }

                case RecordingPhase.OpeningDraining:
                    if (!RecordingFenceQuiescent())
                    {
                        return false;
                    }

                    if (!TryBuildOpenEvidence())
                    {
                        return true;
                    }

                    _recordingPhase = RecordingPhase.OpeningCommitting;
                    return TryCommitOpenEvidence() || true;

                case RecordingPhase.OpeningCommitting:
                    return TryCommitOpenEvidence();

                case RecordingPhase.ClosingDraining:
                {
                    // キューに入った義務、とりわけ保留中のバリアは、フェンスのメンバーで、
                    // ここで吸い上げられます。フェンスが、それらを残したまま静まることは
                    // ありません。
                    DrainRecordingEvidence();

                    // 整然と閉じている最中に吸い上げられているメンバーが上げた劣化は、閉じ方を
                    // 正直なものにします。理由は Completed から1回だけ格下げされ、戻ることは
                    // 決してありません。
                    var degraded = _recordingCoordinator!.CloseRequested;
                    if (degraded.HasValue && _pendingCloseReason.IsCompleted)
                    {
                        _pendingCloseReason = RecordingCloseReason.Incomplete(degraded.Value);
                    }

                    if (!RecordingFenceQuiescent())
                    {
                        return false;
                    }

                    // セットされた待機は、最終のスナップショットの前に Cancelled として解決します
                    // （guarantees.md §5.9）。各解決は、そのオブザーバーに届きます。
                    if (_waits.Count > 0)
                    {
                        var operations = new List<OperationId>(_waits.Keys);
                        foreach (var operation in operations)
                        {
                            ResolveWait(operation, PredicateResolution.Cancelled);
                        }
                    }

                    if (_recordingEvidenceQueue.Count > 0)
                    {
                        // キャンセルの E6b が、Pending というシンクの答えで留まっています。
                        // その上に E7 をコミットすると、カットが落ちて、Completed の成果物に
                        // 対応しない E6a が残ってしまいます（reader rule R1）。フェンスは
                        // 後のターンで確認し直します。
                        return true;
                    }

                    if (!TryBuildCloseEvidence())
                    {
                        return true;
                    }

                    _recordingPhase = RecordingPhase.ClosingCommitting;
                    return TryCommitCloseEvidence() || true;
                }

                case RecordingPhase.ClosingCommitting:
                    return TryCommitCloseEvidence();

                default:
                    return false;
            }
        }

        private bool RecordingFenceQuiescent() =>
            _active == null
            && _admitted.Count == 0
            && _committingEvidence.Count == 0
            && _stalledAdmissions.Count == 0
            && _recordingEvidenceQueue.Count == 0;

        private bool TryBuildOpenEvidence()
        {
            if (_pendingOpenEvidence != null)
            {
                return true;
            }

            var request = _recordingRequest!;
            RecordMaterialization? baseSnapshot;
            try
            {
                if (
                    !RecordObservation.TryMaterializeView(
                        request.RecordView,
                        request.Scope,
                        null,
                        out baseSnapshot,
                        out _
                    )
                )
                {
                    FailRecordingOpen("OpenFailed");
                    return false;
                }
            }
            catch (KernelFaultException)
            {
                // 要求の中の、登録されていないビューや Record でないビューは、呼び出し側の
                // 誤りで、拒否として答えられます。カーネルの障害には決してなりません。
                FailRecordingOpen("UnknownRecordView");
                return false;
            }

            if (
                RecordObservation.TryLease(baseSnapshot!, _recordingOperation)
                != LeaseAnswer.Retained
            )
            {
                FailRecordingOpen("OpenFailed");
                return false;
            }

            _pendingOpenEvidence = new OpenEvidence(
                _recordingOperation,
                request.Profile,
                request.RecordView,
                request.Scope,
                request.RedactionPolicy,
                RecordObservation.SnapshotCatalog(),
                baseSnapshot!,
                Incarnation
            );
            return true;
        }

        private bool TryCommitOpenEvidence()
        {
            switch (_recordingCoordinator!.PrepareOpenEvidence(_pendingOpenEvidence!))
            {
                case EvidenceReadiness.Ready:
                    _recordingPhase = RecordingPhase.Active;
                    _pendingOpenEvidence = null;
                    _recordingObserver!.OnOpened(_recordingOperation);
                    Emit(_recordingLifecycleKind, EventCausation.None, detailCode: "Opened");
                    return true;
                case EvidenceReadiness.Fault:
                    FailRecordingOpen("OpenFailed");
                    return true;
                default:
                    return false;
            }
        }

        private void FailRecordingOpen(string reasonCode)
        {
            RecordObservation.ReleaseRecording(_recordingOperation);
            var observer = _recordingObserver!;
            var operation = _recordingOperation;
            ResetRecordingState();
            observer.OnOpenRefused(operation, reasonCode);
            Emit(_recordingLifecycleKind, EventCausation.None, detailCode: reasonCode);
        }

        private bool TryBuildCloseEvidence()
        {
            if (_pendingCloseEvidence != null)
            {
                return true;
            }

            RecordMaterialization? finalSnapshot;
            try
            {
                if (
                    !RecordObservation.TryMaterializeView(
                        _recordingRequest!.RecordView,
                        _recordingRequest.Scope,
                        null,
                        out finalSnapshot,
                        out _
                    )
                )
                {
                    FailRecordingClose("CloseFailed");
                    return false;
                }
            }
            catch (KernelFaultException)
            {
                FailRecordingClose("CloseFailed");
                return false;
            }

            if (
                RecordObservation.TryLease(finalSnapshot!, _recordingOperation)
                != LeaseAnswer.Retained
            )
            {
                FailRecordingClose("CloseFailed");
                return false;
            }

            _pendingCloseEvidence = new CloseEvidence(
                _recordingOperation,
                _pendingCloseReason,
                finalSnapshot!
            );
            return true;
        }

        private bool TryCommitCloseEvidence()
        {
            switch (_recordingCoordinator!.CommitCloseEvidence(_pendingCloseEvidence!))
            {
                case EvidenceReadiness.Ready:
                {
                    var observer = _recordingObserver!;
                    var operation = _recordingOperation;
                    var reason = _pendingCloseEvidence!.Reason;
                    RecordObservation.ReleaseRecording(operation);
                    ResetRecordingState();
                    observer.OnClosed(operation, reason);
                    Emit(_recordingLifecycleKind, EventCausation.None, detailCode: "Closed");
                    return true;
                }

                case EvidenceReadiness.Fault:
                    // E7 は書かれていません。読み手は Interrupted と推測します。制御の操作は
                    // Failed と答えます（guarantees.md §7）。
                    FailRecordingClose("SinkFault");
                    return true;
                default:
                    return false;
            }
        }

        private void FailRecordingClose(string reasonCode)
        {
            RecordObservation.ReleaseRecording(_recordingOperation);
            var observer = _recordingObserver!;
            var operation = _recordingOperation;
            ResetRecordingState();
            observer.OnFailed(operation, reasonCode);
            Emit(_recordingLifecycleKind, EventCausation.None, detailCode: reasonCode);
        }

        private void ResetRecordingState()
        {
            _recordingPhase = RecordingPhase.NotRecording;
            _recordingOperation = default;
            _recordingObserver = null;
            _recordingRequest = null;
            _pendingOpenEvidence = null;
            _pendingCloseEvidence = null;
            _pendingCloseReason = default;
            _recordingEvidenceQueue.Clear();
            _recordingViewSequence = 0;
        }

        private void ProcessTeardown()
        {
            if (_tornDown)
            {
                return;
            }

            // 撤収の順序です（ADR 0015）。まず待機が解決し、次に、観測サービスがまだ
            // アドレス付けできる間にコーディネーターへ通知されます。永続的な
            // Incomplete(IncarnationChanged) の閉じ方を試せる、唯一の機会です。
            // そのあとでのみ、ストアが消え、インカーネーションの印自体が撤収されます。
            var operations = new List<OperationId>(_waits.Keys);
            foreach (var operation in operations)
            {
                ResolveWait(operation, PredicateResolution.Cancelled);
            }

            _recordingCoordinator?.NotifyTeardown();
            if (_recordingObserver != null && _recordingPhase != RecordingPhase.NotRecording)
            {
                var observer = _recordingObserver;
                var recording = _recordingOperation;
                ResetRecordingState();
                observer.OnFailed(recording, "IncarnationChanged");
            }

            _tornDown = true;
            _active = null;
            _admitted.Clear();
            _committingEvidence.Clear();
            _stalledAdmissions.Clear();
            _executor?.Detach();

            foreach (var stranded in _recoveryIndex.DrainPending())
            {
                Emit(
                    EventKind.IncarnationLifecycle,
                    EventCausation.None,
                    request: stranded,
                    detailCode: "Stranded"
                );
            }

            // 先送りされたスナップショットのオブザーバーはすべて、ちょうど1回だけ答えを
            // 受け取ります。有効なピン、保持された変更後の基盤、タイムライン、キャッシュは、
            // インカーネーションと一緒に解放されます。
            foreach (var deferred in _deferredSnapshots)
            {
                deferred.Observer.OnRefused(deferred.Operation, "TornDown");
            }

            _deferredSnapshots.Clear();
            _pinnedSnapshots.Clear();
            _afterBases.Clear();
            _timeline.Clear();
            _stateStore.Clear();

            PublishStatus();
            Emit(EventKind.IncarnationLifecycle, EventCausation.None, detailCode: "TornDown");
        }

        private void AdoptPublication(SourcePublicationMessage message)
        {
            var publication = message.Publication;
            if (
                !_sourceTable.TryAdopt(
                    publication.Source,
                    publication.Document,
                    message.ApproximateBytes,
                    _nodeStore
                )
            )
            {
                Emit(
                    new EventKind("PublicationRejected"),
                    publication.Causation,
                    detailCode: "ContractViolationOrUnknownSource"
                );
                return;
            }

            // ソースだけの前進は、引用できる受理の順序を持ちません（ADR 0009）。
            NoteRevisionCause(null);
            Emit(
                EventKind.SourcePublicationAdopted,
                publication.Causation,
                revision: _nodeStore.Revision
            );

            // 有効な、制御された仕事の外で起きた公開が、記録されたインタラクションの効果の
            // 期間の中に届くと、汚染に参加します（observation-state.md §7.2）。免除されるのは、
            // 有効な要求自身の因果だけです。別の要求の因果は、この制御された仕事にとっては
            // 依然として外部のものです。
            var intersecting =
                _active != null
                && _active.EffectStarted
                && !(
                    publication.Causation.Kind == EventCausationKind.Request
                    && publication.Causation.Request.Equals(_active.Request)
                );
            if (intersecting)
            {
                _active!.Contaminated = true;
                Emit(
                    EventKind.ContaminationObserved,
                    publication.Causation,
                    request: _active.Request,
                    revision: _nodeStore.Revision
                );
            }

            // 2つ目の E5 の場所です（ADR 0015）。因果が、制御された仕事の外にあるソースの
            // 変更です。要求が原因の公開（別の要求のものでも）は、制御された仕事です。
            // その変更は、その要求自身の証拠の連鎖に帰せられるので、上では汚染しますが、
            // バリアは上げません。
            if (publication.Causation.Kind != EventCausationKind.Request)
            {
                AccumulateExternalBarrier(
                    publication.Causation.Kind == EventCausationKind.External
                        ? publication.Causation.ExternalHint
                        : publication.Source.Value,
                    intersecting ? _active!.Request : (RequestId?)null
                );
            }
        }

        private MaterializationLookup PinReader(SecurityDomainId domain)
        {
            // カーネルの生の記述子は2つとも、オプションだけでパラメーター化されます。
            // 1回だけ作り、すべての評価の読み取りで使い回します。
            var record = domain.Equals(_options.RecordDomain);
            var descriptor = record
                ? _kernelRawRecordView ??= BuildKernelRawView(ViewFamily.Record)
                : _kernelRawAgentView ??= BuildKernelRawView(ViewFamily.Agent);
            var result = ObservationProjector.Materialize(
                _nodeStore,
                _sourceTable,
                descriptor,
                domain,
                _currentLogicalNow,
                new ObservationBudget(
                    _options.MaxMaterializationBytes,
                    _options.MaxMaterializationNodes
                ),
                _options.MaxObservationFieldBytes,
                _options.MaxCompletenessEntries,
                _projectionScratch
            );
            return new MaterializationLookup(result.Materialization);
        }

        private ViewContractDescriptor BuildKernelRawView(ViewFamily family) =>
            new ViewContractDescriptor(
                _kernelView,
                family,
                ViewContractDescriptor.RootScope,
                _options.MaxMaterializationNodes,
                _options.MaxObservationFieldBytes,
                includeKeylessNodes: false
            );

        private void PublishStatus()
        {
            var entries = new List<KeyValuePair<RequestId, StatusBoard.Entry>>();
            foreach (var pair in PendingEntries())
            {
                entries.Add(pair);
            }

            foreach (var pair in TerminalEntries())
            {
                entries.Add(pair);
            }

            _statusBoard.Publish(entries);
        }

        private IEnumerable<KeyValuePair<RequestId, StatusBoard.Entry>> PendingEntries()
        {
            foreach (var pair in _recoveryIndex.Pendings)
            {
                yield return new KeyValuePair<RequestId, StatusBoard.Entry>(
                    pair.Key,
                    new StatusBoard.Entry(pair.Value.Principal, QueryAnswer.Pending)
                );
            }
        }

        private IEnumerable<KeyValuePair<RequestId, StatusBoard.Entry>> TerminalEntries()
        {
            foreach (var pair in _recoveryIndex.Terminals)
            {
                yield return new KeyValuePair<RequestId, StatusBoard.Entry>(
                    pair.Key,
                    new StatusBoard.Entry(
                        pair.Value.Principal,
                        pair.Value.Outcome == InteractionOutcome.Rejected
                        && pair.Value.RejectionReason.HasValue
                            ? QueryAnswer.Rejected(pair.Value.RejectionReason.Value)
                            : QueryAnswer.Terminal(pair.Value.Outcome)
                    )
                );
            }
        }

        private void Emit(
            EventKind kind,
            EventCausation causation,
            RequestId? request = null,
            OperationId? operation = null,
            LogicalOrder? order = null,
            SourceRevision? revision = null,
            string? detailCode = null
        )
        {
            // フィールド単位の発行です。トレースのイベントごとに SemanticEvent の確保は
            // ありません（リングは、スナップショットされたときにだけ公開用のイベントを実体化します）。
            _trace.Emit(
                kind,
                Incarnation,
                causation,
                request,
                operation,
                order,
                revision,
                detailCode
            );
        }

        internal enum InteractionState
        {
            Validating,
            Invoking,
            WaitingCompletion,
            Observing,
            CommittingEvidence,
            Terminal,
        }

        private sealed class Interaction
        {
            internal Interaction(
                RequestId request,
                LogicalOrder order,
                SemanticFingerprint fingerprint,
                CapabilityInvocation invocation,
                InvocationPayload payload,
                IdentityEnvelope envelope,
                SecurityDomainId domain,
                NodeRef target,
                CapabilityContractDescriptor descriptor
            )
            {
                Request = request;
                Order = order;
                Fingerprint = fingerprint;
                Invocation = invocation;
                Payload = payload;
                Envelope = envelope;
                Domain = domain;
                Target = target;
                Descriptor = descriptor;
                State = InteractionState.Validating;
            }

            internal RequestId Request { get; }

            internal LogicalOrder Order { get; }

            internal SemanticFingerprint Fingerprint { get; }

            internal CapabilityInvocation Invocation { get; }

            internal InvocationPayload? Payload { get; set; }

            internal IdentityEnvelope Envelope { get; }

            internal SecurityDomainId Domain { get; }

            internal NodeRef Target { get; }

            internal CapabilityContractDescriptor Descriptor { get; }

            internal InteractionState State { get; set; }

            internal EffectPermitToken? Permit { get; set; }

            internal bool EffectPermitted { get; set; }

            internal bool EffectStarted { get; set; }

            internal bool Fenced { get; set; }

            internal EffectCompletion? Completion { get; set; }

            internal bool CancellationRequested { get; set; }

            internal bool CancellationDelivered { get; set; }

            internal LogicalOrder? CancelRequestedOrder { get; set; }

            internal bool Contaminated { get; set; }

            internal SemanticFingerprint[]? CommittedChildFingerprints { get; set; }

            internal TerminalEvidence? PendingTerminal { get; set; }
        }

        private sealed class PendingBarrier
        {
            internal PendingBarrier(string hint)
            {
                Hint = hint;
            }

            internal string Hint { get; }

            internal SourceRevision Revision { get; set; }

            internal List<RequestId> Contaminated { get; } = new List<RequestId>();
        }

        private sealed class WaitEntry
        {
            internal WaitEntry(
                OperationId operation,
                PredicateContractRef predicate,
                PredicateDefinition definition,
                SecurityDomainId domain,
                long timeoutAtLogicalTime,
                IWaitObserver observer,
                bool recordedArm
            )
            {
                Operation = operation;
                Predicate = predicate;
                Definition = definition;
                Domain = domain;
                TimeoutAtLogicalTime = timeoutAtLogicalTime;
                Observer = observer;
                RecordedArm = recordedArm;
            }

            internal OperationId Operation { get; }

            internal PredicateContractRef Predicate { get; }

            internal PredicateDefinition Definition { get; }

            internal SecurityDomainId Domain { get; }

            internal long TimeoutAtLogicalTime { get; }

            internal IWaitObserver Observer { get; }

            internal bool RecordedArm { get; set; }
        }

        private sealed class TerminalDetails
        {
            private TerminalDetails(InteractionOutcome outcome)
            {
                Outcome = outcome;
            }

            internal InteractionOutcome Outcome { get; }

            internal RejectionReason? RejectionReason { get; private set; }

            internal FaultCode? FaultCode { get; private set; }

            internal CancellationPhase? CancellationPhase { get; private set; }

            internal string? CancellationDisposition { get; private set; }

            internal PostconditionResult? Postcondition { get; private set; }

            internal static TerminalDetails Succeeded(PostconditionResult? postcondition) =>
                new TerminalDetails(InteractionOutcome.Succeeded) { Postcondition = postcondition };

            internal static TerminalDetails Rejected(RejectionReason reason) =>
                new TerminalDetails(InteractionOutcome.Rejected) { RejectionReason = reason };

            internal static TerminalDetails Faulted(
                FaultCode code,
                bool effectPermitted,
                bool effectStarted,
                PostconditionResult? postcondition = null
            ) =>
                new TerminalDetails(InteractionOutcome.Faulted)
                {
                    FaultCode = code,
                    Postcondition = postcondition,
                };

            internal static TerminalDetails Cancelled(
                CancellationPhase phase,
                string? disposition = null
            ) =>
                new TerminalDetails(InteractionOutcome.Cancelled)
                {
                    CancellationPhase = phase,
                    CancellationDisposition = disposition,
                };
        }

        private sealed class BootstrapRegistry : IBootstrapRegistry
        {
            private readonly KernelRuntime _runtime;

            internal BootstrapRegistry(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public NodeRef RegisterNode(NodeRegistration registration)
            {
                RequireBootstrapPhase();
                return _runtime._nodeStore.Register(registration);
            }

            public void RegisterCapabilityContract(CapabilityContractDescriptor descriptor)
            {
                RequireBootstrapPhase();
                if (descriptor == null)
                {
                    throw new ArgumentNullException(nameof(descriptor));
                }

                if (_runtime._capabilityContracts.ContainsKey(descriptor.Contract))
                {
                    throw new ArgumentException(
                        "Duplicate capability contract.",
                        nameof(descriptor)
                    );
                }

                _runtime._capabilityContracts.Add(descriptor.Contract, descriptor);
            }

            public void RegisterStateSource(StateSourceRegistration registration)
            {
                RequireBootstrapPhase();
                _runtime._sourceTable.Register(registration);
            }

            public void RegisterViewContract(ViewContractDescriptor descriptor)
            {
                RequireBootstrapPhase();
                if (descriptor == null)
                {
                    throw new ArgumentNullException(nameof(descriptor));
                }

                if (descriptor.Contract.Id.Value.StartsWith("kernel-raw", StringComparison.Ordinal))
                {
                    throw new ArgumentException(
                        "The kernel-raw identifier family is reserved (observation-state.md 1).",
                        nameof(descriptor)
                    );
                }

                if (_runtime._viewContracts.Count >= _runtime._options.MaxRegisteredViewContracts)
                {
                    throw new ArgumentException(
                        "Registered view contracts are at capacity.",
                        nameof(descriptor)
                    );
                }

                if (_runtime._viewContracts.ContainsKey(descriptor.Contract))
                {
                    throw new ArgumentException("Duplicate view contract.", nameof(descriptor));
                }

                _runtime._viewContracts.Add(descriptor.Contract, descriptor);
            }

            public void RegisterPredicateContract(
                PredicateContractRef contract,
                PredicateDefinition definition
            )
            {
                RequireBootstrapPhase();
                if (contract.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default contract is required.",
                        nameof(contract)
                    );
                }

                if (definition == null)
                {
                    throw new ArgumentNullException(nameof(definition));
                }

                if (
                    _runtime._predicateContracts.Count
                    >= _runtime._options.MaxRegisteredPredicateContracts
                )
                {
                    throw new ArgumentException(
                        "Registered predicate contracts are at capacity.",
                        nameof(contract)
                    );
                }

                if (_runtime._predicateContracts.ContainsKey(contract))
                {
                    throw new ArgumentException("Duplicate predicate contract.", nameof(contract));
                }

                _runtime._predicateContracts.Add(contract, definition);
            }

            private void RequireBootstrapPhase()
            {
                if (_runtime._started)
                {
                    throw new KernelFaultException(
                        "Bootstrap registration is only valid before Start (ADR 0010)."
                    );
                }
            }
        }

        private sealed class NodeRegistryFacade : INodeRegistry
        {
            private readonly KernelRuntime _runtime;

            internal NodeRegistryFacade(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public void Register(NodeRegistration registration, IRegistrationObserver? observer)
            {
                if (registration == null)
                {
                    throw new ArgumentNullException(nameof(registration));
                }

                _runtime._mailbox.EnqueueControl(
                    new RegistrationMessage(
                        RegistrationMessage.Operation.Register,
                        registration,
                        default,
                        null,
                        default,
                        false,
                        observer
                    )
                );
            }

            public void Unregister(NodeRef node, IRegistrationObserver? observer)
            {
                _runtime._mailbox.EnqueueControl(
                    new RegistrationMessage(
                        RegistrationMessage.Operation.Unregister,
                        null,
                        node,
                        null,
                        default,
                        false,
                        observer
                    )
                );
            }

            public void UpdateAttributes(
                NodeRef node,
                ValueArray<NodeAttribute> updates,
                IRegistrationObserver? observer
            )
            {
                if (updates == null)
                {
                    throw new ArgumentNullException(nameof(updates));
                }

                _runtime._mailbox.EnqueueControl(
                    new RegistrationMessage(
                        RegistrationMessage.Operation.UpdateAttributes,
                        null,
                        node,
                        updates,
                        default,
                        false,
                        observer
                    )
                );
            }

            public void SetCapabilityAvailability(
                NodeRef node,
                CapabilityContractRef capability,
                bool available,
                IRegistrationObserver? observer
            )
            {
                _runtime._mailbox.EnqueueControl(
                    new RegistrationMessage(
                        RegistrationMessage.Operation.SetAvailability,
                        null,
                        node,
                        null,
                        capability,
                        available,
                        observer
                    )
                );
            }
        }

        private sealed class IngressSink : IIngressSink
        {
            private readonly KernelRuntime _runtime;

            internal IngressSink(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public void Submit(IntentSubmission submission)
            {
                if (submission == null)
                {
                    throw new ArgumentNullException(nameof(submission));
                }

                // 同期のエグゼキューター呼び出しの最中の、入れ子の提出は、すべてのスレッドで
                // 拒否されます（kernel-execution.md §5）。続きは継続です。
                if (_runtime._executingEffect)
                {
                    submission.Observer?.OnRejected(
                        submission.Request,
                        RejectionReason.ReentrantDispatch
                    );
                    return;
                }

                var humanPriority = submission.Envelope.Provenance == Provenance.HumanDirected;
                if (
                    !_runtime._mailbox.TryEnqueueSubmission(
                        new SubmissionMessage(submission, humanPriority)
                    )
                )
                {
                    submission.Observer?.OnRejected(
                        submission.Request,
                        RejectionReason.CapacityExhausted
                    );
                }
            }

            public void ReportObservedExternal(ObservedExternalReport report)
            {
                if (report == null)
                {
                    throw new ArgumentNullException(nameof(report));
                }

                _runtime._mailbox.EnqueueControl(new ObservedExternalMessage(report));
            }

            public PublicationAnswer PublishSourceDocument(SourcePublication publication)
            {
                if (publication == null)
                {
                    throw new ArgumentNullException(nameof(publication));
                }

                var bytes = EstimateBytes(publication.Document);
                return _runtime._mailbox.EnqueuePublication(
                    new SourcePublicationMessage(publication, bytes)
                );
            }

            private static int EstimateBytes(SourceDocument document)
            {
                var bytes = 64;
                foreach (var field in document.Fields)
                {
                    bytes += 32 + (field.Name.Length * 2) + (RenderedLength(field.Value) * 2);
                }

                return bytes;
            }

            private static int RenderedLength(FieldValue value)
            {
                switch (value.Kind)
                {
                    case FieldValueKind.String:
                        return value.AsString.Length;
                    case FieldValueKind.Integer:
                        return DecimalDigits(value.AsInteger);
                    case FieldValueKind.Boolean:
                        return value.AsBoolean ? 4 : 5;
                    case FieldValueKind.Float:
                        return value.ToString().Length;
                    default:
                        return 4; // "null" です
                }
            }

            private static int DecimalDigits(long value)
            {
                if (value == long.MinValue)
                {
                    return 20; // |-9223372036854775808| の桁数です
                }

                var digits = value < 0 ? 2 : 1;
                for (var magnitude = value < 0 ? -value : value; magnitude >= 10; magnitude /= 10)
                {
                    digits++;
                }

                return digits;
            }
        }

        private sealed class CompletionSink : IEffectCompletionSink
        {
            private readonly KernelRuntime _runtime;

            internal CompletionSink(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public void ReportFenceReached(EffectPermitToken permit)
            {
                _runtime._mailbox.EnqueuePostFence(new FenceMessage(permit));
            }

            public void ReportCompletion(EffectCompletion completion)
            {
                if (completion == null)
                {
                    throw new ArgumentNullException(nameof(completion));
                }

                _runtime._mailbox.EnqueuePostFence(new CompletionMessage(completion));
            }
        }

        private sealed class ControlFacade : IKernelControl
        {
            private readonly KernelRuntime _runtime;

            internal ControlFacade(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public void RequestCancel(RequestId request)
            {
                if (request.IsDefault)
                {
                    throw new ArgumentException(
                        "Cancel requires a non-default RequestId.",
                        nameof(request)
                    );
                }

                _runtime._mailbox.EnqueueControl(new CancelMessage(request));
            }

            public OperationId ArmWait(
                PredicateContractRef predicate,
                Principal principal,
                long timeoutAtLogicalTime,
                IWaitObserver observer
            )
            {
                if (predicate.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default predicate is required.",
                        nameof(predicate)
                    );
                }

                if (principal == null)
                {
                    throw new ArgumentNullException(nameof(principal));
                }

                if (observer == null)
                {
                    throw new ArgumentNullException(nameof(observer));
                }

                var operation = new OperationId(
                    "wait-"
                        + Interlocked
                            .Increment(ref _runtime._waitCounter)
                            .ToString(CultureInfo.InvariantCulture)
                );
                _runtime._mailbox.EnqueueControl(
                    new ArmWaitMessage(
                        operation,
                        predicate,
                        principal,
                        timeoutAtLogicalTime,
                        observer
                    )
                );
                return operation;
            }

            public void CancelWait(OperationId operation)
            {
                if (operation.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default operation is required.",
                        nameof(operation)
                    );
                }

                _runtime._mailbox.EnqueueControl(new CancelWaitMessage(operation));
            }

            public void EvaluateAssertions(AssertionBatch batch)
            {
                if (batch == null)
                {
                    throw new ArgumentNullException(nameof(batch));
                }

                if (batch.Predicates.Count > PredicateStructuralBounds.Default.MaxBatchSize)
                {
                    throw new ArgumentException(
                        "The batch exceeds the configured batch-size bound.",
                        nameof(batch)
                    );
                }

                _runtime._mailbox.EnqueueControl(new AssertionMessage(batch));
            }

            public void AcquireExclusiveControl(SecurityDomainId holder)
            {
                if (holder.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default holder is required.",
                        nameof(holder)
                    );
                }

                _runtime._mailbox.EnqueueControl(new GateMessage(holder, acquire: true));
            }

            public void ReleaseExclusiveControl()
            {
                _runtime._mailbox.EnqueueControl(new GateMessage(default, acquire: false));
            }

            public void TearDownIncarnation()
            {
                _runtime._mailbox.EnqueueControl(new TeardownMessage());
            }

            public OperationId RequestSnapshot(
                ViewContractRef view,
                Principal principal,
                string scope,
                ISnapshotObserver observer
            )
            {
                if (view.IsDefault)
                {
                    throw new ArgumentException("A non-default view is required.", nameof(view));
                }

                if (principal == null)
                {
                    throw new ArgumentNullException(nameof(principal));
                }

                ContractGrammar.ValidateIdentifier(scope, nameof(scope));
                if (observer == null)
                {
                    throw new ArgumentNullException(nameof(observer));
                }

                var operation = new OperationId(
                    "snapshot-"
                        + Interlocked
                            .Increment(ref _runtime._waitCounter)
                            .ToString(System.Globalization.CultureInfo.InvariantCulture)
                );
                _runtime._mailbox.EnqueueControl(
                    new SnapshotRequestMessage(operation, view, principal, scope, observer)
                );
                return operation;
            }

            public void ReleaseSnapshot(OperationId operation)
            {
                if (operation.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default operation is required.",
                        nameof(operation)
                    );
                }

                _runtime._mailbox.EnqueueControl(new ReleaseSnapshotMessage(operation));
            }
        }

        private sealed class RecordObservationFacade : IRecordObservationServices
        {
            private readonly KernelRuntime _runtime;

            internal RecordObservationFacade(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public bool CanAddress =>
                _runtime._options.CanonicalStateCodec != null && !_runtime._tornDown;

            public bool RecordViewIsRevisionPure => !_runtime._sampledVisibleToRecord;

            public bool TryMaterializeView(
                ViewContractRef view,
                string scope,
                SourceRevision? expectedBasis,
                out RecordMaterialization? materialization,
                out bool basisMismatch
            )
            {
                if (_runtime._options.CanonicalStateCodec == null)
                {
                    throw new KernelFaultException(
                        "Record materialization requires the canonical-state codec (ADR 0011)."
                    );
                }

                if (
                    !_runtime._viewContracts.TryGetValue(view, out var descriptor)
                    || descriptor.Family != ViewFamily.Record
                )
                {
                    throw new KernelFaultException(
                        "Record materialization requires a registered Record-family view."
                    );
                }

                ContractGrammar.ValidateIdentifier(scope, nameof(scope));
                if (!_runtime.IsRequestableScope(scope, descriptor, _runtime._options.RecordDomain))
                {
                    throw new KernelFaultException(
                        "The requested scope is outside the registered view contract's scope."
                    );
                }

                if (
                    expectedBasis.HasValue
                    && !expectedBasis.Value.Equals(_runtime._nodeStore.Revision)
                )
                {
                    // 基盤が動きました。E3 は新しいリビジョンで再実体化します。黙って別リビジョンの
                    // 実体化をすることは、禁止されています。
                    materialization = null;
                    basisMismatch = true;
                    return false;
                }

                var effective = string.Equals(scope, descriptor.Scope, StringComparison.Ordinal)
                    ? descriptor
                    : new ViewContractDescriptor(
                        descriptor.Contract,
                        descriptor.Family,
                        scope,
                        descriptor.MaxNodes,
                        descriptor.MaxFieldBytes,
                        descriptor.IncludeKeylessNodes
                    );
                materialization = _runtime.MaterializeRecord(
                    effective,
                    _runtime.MaterializationCeiling(),
                    out _
                );
                basisMismatch = false;
                return true;
            }

            public LeaseAnswer TryLease(
                RecordMaterialization materialization,
                OperationId recording
            )
            {
                if (materialization == null)
                {
                    throw new ArgumentNullException(nameof(materialization));
                }

                if (recording.IsDefault)
                {
                    throw new ArgumentException(
                        "A lease requires a non-default recording operation.",
                        nameof(recording)
                    );
                }

                if (_runtime._options.CanonicalStateCodec == null)
                {
                    return LeaseAnswer.Unaddressable;
                }

                while (true)
                {
                    var answer = _runtime._stateStore.TryPut(
                        _runtime._options.RecordDomain,
                        materialization.Canonical.Id,
                        materialization.Materialization,
                        materialization.Canonical.Length
                    );
                    switch (answer)
                    {
                        case PutAnswer.Retained:
                            _runtime._stateStore.TryPin(
                                _runtime._options.RecordDomain,
                                materialization.Canonical.Id,
                                LeaseOwner.Of(recording)
                            );
                            return LeaseAnswer.Retained;
                        case PutAnswer.OverBlobBound:
                            return LeaseAnswer.OverBlobBound;
                        default:
                            // 診断用の保持で証拠が失敗することは決してありません。タイムラインのピンを
                            // 古い順に解放し、拒否する前に再試行します。
                            if (!_runtime._timeline.TryEvictOldest())
                            {
                                return LeaseAnswer.OverBudget;
                            }

                            break;
                    }
                }
            }

            public bool TryGetAfterMaterialization(
                RequestId request,
                out RecordMaterialization? materialization
            )
            {
                if (request.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default request is required.",
                        nameof(request)
                    );
                }

                if (_runtime._afterBases.TryGetValue(request, out var retained))
                {
                    materialization = retained;
                    return true;
                }

                materialization = null;
                return false;
            }

            public void ReleaseRecording(OperationId recording)
            {
                if (recording.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default recording operation is required.",
                        nameof(recording)
                    );
                }

                _runtime._stateStore.ReleaseOwner(LeaseOwner.Of(recording));
            }

            public RecordingCatalog SnapshotCatalog()
            {
                // 決定的な順序です。ピン留めされた表はコントラクトの id で並ぶので、同じ
                // ブートストラップからは同じ E1 のバイト列が得られます。
                var completions = new CompletionBinding[_runtime._capabilityContracts.Count];
                var index = 0;
                foreach (var pair in _runtime._capabilityContracts)
                {
                    completions[index++] = new CompletionBinding(
                        pair.Key,
                        pair.Value.CompletionProfile
                    );
                }

                Array.Sort(completions, static (left, right) =>
                {
                    var byId = string.CompareOrdinal(
                        left.Capability.Id.Value,
                        right.Capability.Id.Value
                    );
                    if (byId != 0)
                    {
                        return byId;
                    }

                    var byMajor = left.Capability.Version.Major.CompareTo(
                        right.Capability.Version.Major
                    );
                    return byMajor != 0
                        ? byMajor
                        : left.Capability.Version.Minor.CompareTo(right.Capability.Version.Minor);
                });

                var predicates = new PredicateContractRef[_runtime._predicateContracts.Count];
                index = 0;
                foreach (var pair in _runtime._predicateContracts)
                {
                    predicates[index++] = pair.Key;
                }

                Array.Sort(predicates, static (left, right) =>
                {
                    var byId = string.CompareOrdinal(left.Id.Value, right.Id.Value);
                    if (byId != 0)
                    {
                        return byId;
                    }

                    var byMajor = left.Version.Major.CompareTo(right.Version.Major);
                    return byMajor != 0
                        ? byMajor
                        : left.Version.Minor.CompareTo(right.Version.Minor);
                });

                return new RecordingCatalog(
                    ValueArray<CompletionBinding>.From(completions),
                    _runtime._sourceTable.SnapshotBindings(),
                    ValueArray<PredicateContractRef>.From(predicates),
                    BootstrapStateSourceTableVersion
                );
            }

            public void ReleaseLease(ContentId id, OperationId recording)
            {
                if (id.IsDefault)
                {
                    throw new ArgumentException("A non-default ContentId is required.", nameof(id));
                }

                if (recording.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default recording operation is required.",
                        nameof(recording)
                    );
                }

                _runtime._stateStore.Release(
                    _runtime._options.RecordDomain,
                    id,
                    LeaseOwner.Of(recording)
                );
            }
        }

        private sealed class RecordingControlFacade : IRecordingControl
        {
            private readonly KernelRuntime _runtime;

            internal RecordingControlFacade(KernelRuntime runtime)
            {
                this._runtime = runtime;
            }

            public OperationId OpenRecording(
                RecordingOpenRequest request,
                IRecordingObserver observer
            )
            {
                if (request == null)
                {
                    throw new ArgumentNullException(nameof(request));
                }

                if (observer == null)
                {
                    throw new ArgumentNullException(nameof(observer));
                }

                var operation = new OperationId(
                    "recording-"
                        + Interlocked
                            .Increment(ref _runtime._recordingCounter)
                            .ToString(CultureInfo.InvariantCulture)
                );
                _runtime._mailbox.EnqueueControl(
                    new OpenRecordingMessage(operation, request, observer)
                );
                return operation;
            }

            public void CloseRecording(OperationId recording, IRecordingObserver observer)
            {
                if (recording.IsDefault)
                {
                    throw new ArgumentException(
                        "A non-default recording operation is required.",
                        nameof(recording)
                    );
                }

                if (observer == null)
                {
                    throw new ArgumentNullException(nameof(observer));
                }

                _runtime._mailbox.EnqueueControl(new CloseRecordingMessage(recording, observer));
            }
        }
    }
}
