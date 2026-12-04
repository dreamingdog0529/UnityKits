using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter
{
    public sealed class SignalRouterKernel : IAdvanceable, IDisposable
    {
        private const string KernelViewId = "kernel-raw";

        private const int BootstrapStateSourceTableVersion = 1;

        private const string PreEffectDisposition = "PreEffect";

        // EventKindはキャッシュする。構築はアクセスのたびに検証するため
        private static readonly EventKind _recordingLifecycleKind = new EventKind("RecordingLifecycle");

        private static readonly Action<ILogger, string, Exception?> _codecFailure = LoggerMessage.Define<string>(LogLevel.Error, new EventId(3, "Error"), "{Message}");

        private readonly ResolvedKernelConfiguration _options;
        private readonly ILogger _logger;
        private readonly ISessionRecorder _coordinator;
        private readonly Mailbox _mailbox;
        private readonly NodeStore _nodeStore;
        private readonly SourceSlotTable _sourceTable;
        private readonly RecoveryIndex _recoveryIndex;
        private readonly StatusBoard _statusBoard;
        private readonly KernelTraceRing _trace;
        private readonly (string Id, string Version) _kernelView;
        private readonly CompletionSink _completionSink;

        private readonly Dictionary<CapabilityId, CapabilityDescriptor> _capabilities = new Dictionary<CapabilityId, CapabilityDescriptor>();

        private readonly Dictionary<(string Id, string Version), ViewContractDescriptor> _viewContracts = new Dictionary<(string Id, string Version), ViewContractDescriptor>();

        private readonly Dictionary<OperationId, PinnedSnapshot> _pinnedSnapshots = new Dictionary<OperationId, PinnedSnapshot>();

        private readonly Queue<SnapshotRequestMessage> _deferredSnapshots = new Queue<SnapshotRequestMessage>();

        private readonly StateStore _stateStore;
        private readonly TimelineIndex _timeline;

        private readonly Dictionary<OperationId, RecordedObservation> _afterBases = new Dictionary<OperationId, RecordedObservation>();

        private readonly Queue<Interaction> _admitted = new Queue<Interaction>();
        private readonly List<Interaction> _committingEvidence = new List<Interaction>();
        private readonly Dictionary<OperationId, WaitEntry> _waits = new Dictionary<OperationId, WaitEntry>();

        private readonly DeadlineIndex<OperationId> _waitDeadlines = new DeadlineIndex<OperationId>();

        private Interaction? _active;

        private readonly Queue<SubmissionMessage> _stalledAdmissions = new Queue<SubmissionMessage>();
        private bool _started;
        private readonly ProjectionScratch _projectionScratch = new ProjectionScratch();
        private bool _sampledVisibleToAgent;
        private bool _sampledVisibleToRecord;
        private ViewContractDescriptor? _kernelRawRecordView;
        private ViewContractDescriptor? _kernelRawAgentView;
        private bool _tornDown;
        private int _pumping;
        private long _lastMonotonic = long.MinValue;
        private long _logicalOrderCounter;
        private long _operationCounter;
        private long _waitCounter;
        private long _lastWaitEvaluationRevision;
        private long _currentLogicalNow;
        private int _pumpObservationBytesRemaining;
        private int _pumpObservationNodesRemaining;
        private bool _deferredSnapshotServed;
        private long _timelineObservedRevision;
        private bool _timelineGapPending;
        private long _timelineSequence;
        private long _lastCauseRevision;
        private long? _lastCause;
        private string? _gateHolder;
        private bool _gated;
        private ISideEffectExecutor? _executor;
        private volatile bool _executingEffect;
        private readonly bool _coordinatorIsNoOp;
        private bool _disposed;

        private readonly IRecordingSessionRecorder? _recordingCoordinator;
        private RecordingPhase _recordingPhase;
        private OperationId _recordingOperation;
        private IRecordingObserver? _recordingObserver;
        private RecordingOpenRequest? _recordingRequest;
        private OpenEvidence? _pendingOpenEvidence;
        private CloseEvidence? _pendingCloseEvidence;
        private RecordingCloseReason _pendingCloseReason;
        private long _recordingCounter;

        private readonly List<object> _recordingEvidenceQueue = new List<object>();
        private long _recordingViewSequence;

        private enum RecordingPhase
        {
            NotRecording,
            OpeningDraining,
            OpeningCommitting,
            Active,
            ClosingDraining,
            ClosingCommitting,
        }

        public SignalRouterKernel(SignalRouterOptions? options = null)
        {
            _options = (options ?? new SignalRouterOptions()).Resolve();
            _logger = _options.Logger ?? NullLogger<SignalRouterKernel>.Instance;
            _coordinator = _options.Recorder;
            _coordinatorIsNoOp = ReferenceEquals(_coordinator, NullSessionRecorder.Instance);
            _recordingCoordinator = _coordinator as IRecordingSessionRecorder;
            _mailbox = new Mailbox(_options);
            _nodeStore = new NodeStore(_options.InstanceId);
            _sourceTable = new SourceSlotTable();
            _recoveryIndex = new RecoveryIndex(_options.Limits.RecoveryIndexPendingCapacity, _options.Limits.RecoveryIndexTerminalCapacity, _options.Limits.RecoveryIndexTerminalRetentionLogicalTime);
            _statusBoard = new StatusBoard();
            _trace = new KernelTraceRing(_options.Limits.TraceRingCapacity, _options.Limits.TraceRingByteCapacity);
            _kernelView = (KernelViewId, ContractGrammar.DefaultVersion);
            _stateStore = new StateStore(_options.Limits.StateStoreMaxBlobBytes, _options.Limits.StateStoreMaxTotalBytes);
            _timeline = new TimelineIndex(_stateStore, _options);
            _completionSink = new CompletionSink(this);
            Registry = new RegistryFacade(this);
            Recording = new RecordingFacade(this);
            Diagnostics = new DiagnosticsFacade(_trace, _timeline);
        }

        public string InstanceId => _nodeStore.InstanceId;

        public bool IsStarted => _started;

        public long Revision => _nodeStore.Revision;

        public IRegistry Registry { get; }

        public IRecordingController Recording { get; }

        public IDiagnostics Diagnostics { get; }

        public void Start(ISideEffectExecutor executor)
        {
            if (_started)
            {
                throw new KernelFaultException("The kernel is already started.");
            }

            _executor = executor ?? throw new ArgumentNullException(nameof(executor));
            _executor.Attach(_completionSink);

            // サンプリング公開の答えはキャッシュする。セットされた待機のたびにレジストリを走査し直さないため
            _sampledVisibleToAgent = _sourceTable.HasSampledVisibleTo(ViewFamily.Agent);
            _sampledVisibleToRecord = _sourceTable.HasSampledVisibleTo(ViewFamily.Record);

            var defaultRecordKey = (RecordingOpenRequest.DefaultRecordViewId, ContractGrammar.DefaultVersion);
            if (!_viewContracts.ContainsKey(defaultRecordKey))
            {
                _viewContracts.Add(defaultRecordKey, new ViewContractDescriptor(RecordingOpenRequest.DefaultRecordViewId, ViewFamily.Record, ViewContractDescriptor.RootScope, _options.Limits.ObservationBudgetNodes, _options.Limits.MaxObservationFieldBytes, includeKeylessNodes: false));
            }

            _recordingCoordinator?.Bind(Recording);
            _started = true;
        }

        public AdvanceReport Advance(AdvanceBudget budget = default)
        {
            if (budget.IsDefault)
            {
                budget = new AdvanceBudget(AdvanceBudget.DefaultMaxTurns, long.MaxValue, new LogicalTime(_options.MonotonicClock.Now), FramePhase.Update);
            }

            if (Interlocked.CompareExchange(ref _pumping, 1, 0) != 0)
            {
                throw new KernelFaultException("Concurrent advancing: the kernel has a single consumer.");
            }

            try
            {
                if (!_started)
                {
                    throw new KernelFaultException("Advance before Start.");
                }

                CheckMonotonic();
                _currentLogicalNow = budget.LogicalNow.Value;
                _pumpObservationBytesRemaining = _options.Limits.ObservationBudgetBytes;
                _pumpObservationNodesRemaining = _options.Limits.ObservationBudgetNodes;
                _deferredSnapshotServed = false;

                if (!_tornDown)
                {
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

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_started && !_tornDown)
            {
                TearDown();
                if (Volatile.Read(ref _pumping) == 0)
                {
                    Advance(new AdvanceBudget(AdvanceBudget.DefaultMaxTurns, long.MaxValue, new LogicalTime(_options.MonotonicClock.Now), FramePhase.LateUpdate));
                }
            }

            _executor?.Detach();
        }

        public void TearDown()
        {
            _mailbox.EnqueueControl(new TeardownMessage());
        }

        public OperationId Submit(InvocationRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            var operationId = request.OperationId ?? new OperationId("op-" + Interlocked.Increment(ref _operationCounter).ToString(CultureInfo.InvariantCulture));
            var normalized = request.WithOperationId(operationId);

            if (_executingEffect)
            {
                normalized.Observer?.OnRejected(operationId, OutcomeReason.ReentrantDispatch);
                return operationId;
            }

            var humanPriority = normalized.Context.Provenance == Provenance.HumanDirected;
            if (!_mailbox.TryEnqueueSubmission(new SubmissionMessage(normalized, operationId, humanPriority)))
            {
                normalized.Observer?.OnRejected(operationId, OutcomeReason.CapacityExhausted);
            }

            return operationId;
        }

        public OperationId Submit(NodeId nodeId, CapabilityId capabilityId, IReadOnlyDictionary<string, FieldValue>? arguments = null, InvocationContext? context = null)
        {
            InvocationPayload payload;
            if (arguments == null || arguments.Count == 0)
            {
                payload = InvocationPayload.Empty;
            }
            else
            {
                var fields = ImmutableArray.CreateBuilder<NamedField>(arguments.Count);
                foreach (var pair in arguments)
                {
                    fields.Add(new NamedField(pair.Key, pair.Value));
                }

                payload = new InvocationPayload(fields.MoveToImmutable());
            }

            return Submit(new InvocationRequest(nodeId, capabilityId, payload, context));
        }

        public void Cancel(OperationId operationId, string? reason = null)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("Cancel requires a non-default OperationId.", nameof(operationId));
            }

            _mailbox.EnqueueControl(new CancelMessage(operationId));
        }

        public void CompleteSideEffect(SideEffectCompletion completion)
        {
            _completionSink.ReportCompletion(completion);
        }

        public void ReportFenceReached(OperationId operationId)
        {
            _completionSink.ReportFenceReached(operationId);
        }

        public void ReportObservedExternal(ObservedExternalReport report)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            _mailbox.EnqueueControl(new ObservedExternalMessage(report));
        }

        public PublicationAnswer PublishSourceDocument(SourcePublication publication)
        {
            if (publication == null)
            {
                throw new ArgumentNullException(nameof(publication));
            }

            var bytes = EstimateDocumentBytes(publication.Document);
            return _mailbox.EnqueuePublication(new SourcePublicationMessage(publication, bytes));
        }

        public PublicationAnswer PublishState(string sourceKey, IReadOnlyDictionary<string, FieldValue> fields, EventCausation causation = default)
        {
            ContractGrammar.ValidateIdentifier(sourceKey, nameof(sourceKey));
            if (fields == null)
            {
                throw new ArgumentNullException(nameof(fields));
            }

            var builder = ImmutableArray.CreateBuilder<NamedField>(fields.Count);
            foreach (var pair in fields)
            {
                builder.Add(new NamedField(pair.Key, pair.Value));
            }

            return PublishSourceDocument(new SourcePublication(sourceKey, new SourceDocument(builder.MoveToImmutable()), causation));
        }

        public QueryAnswer GetOperation(OperationId operationId, Principal? principal = null)
        {
            return _statusBoard.Query(operationId, principal);
        }

        public ObservationSnapshot TakeObservation(string? viewId = null, string scope = ViewContractDescriptor.RootScope)
        {
            ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            var domain = _options.DefaultPrincipalDomain;
            ViewContractDescriptor descriptor;
            if (viewId != null)
            {
                var key = (ContractGrammar.ValidateIdentifier(viewId, nameof(viewId)), ContractGrammar.DefaultVersion);
                if (!_viewContracts.TryGetValue(key, out descriptor!))
                {
                    throw new ArgumentException($"Unknown view contract '{viewId}'.", nameof(viewId));
                }
            }
            else
            {
                descriptor = new ViewContractDescriptor(KernelViewId, ViewFamily.Agent, scope, _options.Limits.ObservationBudgetNodes, _options.Limits.MaxObservationFieldBytes, includeKeylessNodes: true);
            }

            var budget = new ObservationBudget(_options.Limits.ObservationBudgetBytes, _options.Limits.ObservationBudgetNodes);
            var projected = ObservationProjector.Project(_nodeStore, _sourceTable, descriptor, domain, _currentLogicalNow, budget, _options.Limits.MaxObservationFieldBytes, _options.Limits.MaxCoverageEntries, _projectionScratch);
            if (_options.DeterministicStateCodec != null)
            {
                var encoded = _options.DeterministicStateCodec.Encode(projected.Snapshot);
                return projected.Snapshot.WithContentDigest(encoded.ContentDigest);
            }

            return projected.Snapshot;
        }

        public PredicateEvaluationOutcome Evaluate(PredicateDefinition predicate)
        {
            if (predicate == null)
            {
                throw new ArgumentNullException(nameof(predicate));
            }

            var snapshot = TakeObservation();
            var lookup = new ObservationSnapshotLookup(snapshot);
            return DeterministicPredicateEvaluator.Evaluate(predicate, lookup, PredicateStructuralBounds.Default).Outcome;
        }

        public OperationId RequestSnapshot(string viewId, Principal? principal, string scope, ISnapshotObserver observer, string viewVersion = ContractGrammar.DefaultVersion)
        {
            var validatedViewId = ContractGrammar.ValidateIdentifier(viewId, nameof(viewId));
            var validatedVersion = ContractGrammar.ValidateVersion(viewVersion, nameof(viewVersion));
            ContractGrammar.ValidateIdentifier(scope, nameof(scope));
            if (observer == null)
            {
                throw new ArgumentNullException(nameof(observer));
            }

            var operation = new OperationId("snapshot-" + Interlocked.Increment(ref _waitCounter).ToString(CultureInfo.InvariantCulture));
            _mailbox.EnqueueControl(new SnapshotRequestMessage(operation, validatedViewId, validatedVersion, principal ?? Principal.Default, scope, observer));
            return operation;
        }

        public void ReleaseSnapshot(OperationId operationId)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("A non-default operation is required.", nameof(operationId));
            }

            _mailbox.EnqueueControl(new ReleaseSnapshotMessage(operationId));
        }

        public OperationId ArmWait(string predicateId, PredicateDefinition definition, Principal? principal, long timeoutAtLogicalTime, IWaitObserver observer, string predicateVersion = ContractGrammar.DefaultVersion)
        {
            var descriptor = new RecordedPredicateDescriptor(predicateId, predicateVersion);
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (observer == null)
            {
                throw new ArgumentNullException(nameof(observer));
            }

            var operation = new OperationId("wait-" + Interlocked.Increment(ref _waitCounter).ToString(CultureInfo.InvariantCulture));
            _mailbox.EnqueueControl(new ArmWaitMessage(operation, descriptor, definition, principal ?? Principal.Default, timeoutAtLogicalTime, observer));
            return operation;
        }

        public void CancelWait(OperationId operationId)
        {
            if (operationId.IsDefault)
            {
                throw new ArgumentException("A non-default operation is required.", nameof(operationId));
            }

            _mailbox.EnqueueControl(new CancelWaitMessage(operationId));
        }

        public void EvaluateAssertions(AssertionBatch batch)
        {
            if (batch == null)
            {
                throw new ArgumentNullException(nameof(batch));
            }

            if (batch.Predicates.Length > PredicateStructuralBounds.Default.MaxBatchSize)
            {
                throw new ArgumentException("The batch exceeds the configured batch-size bound.", nameof(batch));
            }

            _mailbox.EnqueueControl(new AssertionMessage(batch));
        }

        public void AcquireExclusiveControl(string holder)
        {
            ContractGrammar.ValidateIdentifier(holder, nameof(holder));
            _mailbox.EnqueueControl(new GateMessage(holder, acquire: true));
        }

        public void ReleaseExclusiveControl()
        {
            _mailbox.EnqueueControl(new GateMessage(null, acquire: false));
        }

        private static int EstimateDocumentBytes(SourceDocument document)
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
                    return 4;
            }
        }

        private static int DecimalDigits(long value)
        {
            if (value == long.MinValue)
            {
                return 20;
            }

            var digits = value < 0 ? 2 : 1;
            for (var magnitude = value < 0 ? -value : value; magnitude >= 10; magnitude /= 10)
            {
                digits++;
            }

            return digits;
        }

        private bool RunOneTurn()
        {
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
                if (_mailbox.TryDequeueSubmission(out var staleSubmission))
                {
                    Reject(staleSubmission.Request, OutcomeReason.InstanceMismatch);
                    return true;
                }

                if (_mailbox.TryDequeuePublication(out var stalePublication))
                {
                    Emit(new EventKind("PublicationRejected"), stalePublication.Publication.Causation, detailCode: "TornDown");
                    return true;
                }

                return false;
            }

            if (_recordingPhase == RecordingPhase.NotRecording || _recordingPhase == RecordingPhase.Active)
            {
                if (_mailbox.TryDequeuePublication(out var publication))
                {
                    AdoptPublication(publication);
                    return true;
                }
            }

            if (TryProgressRecordingEvidence())
            {
                return true;
            }

            if (_recordingEvidenceQueue.Count > 0)
            {
                // 一律に止めると、効果が終わり完了が届いたインタラクションまで証拠キューに人質にされるため、完了を抱えた実行中分だけは止めない。それ以外のカットは引き続き義務を追い越さない
                return _active != null && _active.Completion != null && StepActive();
            }

            if (_stalledAdmissions.Count > 0)
            {
                if (ProcessSubmission(_stalledAdmissions.Peek()))
                {
                    _stalledAdmissions.Dequeue();
                }

                return true;
            }

            if (_recordingPhase == RecordingPhase.NotRecording || _recordingPhase == RecordingPhase.Active)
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

        private bool DeadlinePassed(AdvanceBudget budget)
        {
            var now = _options.MonotonicClock.Now;
            if (now < _lastMonotonic)
            {
                throw new KernelFaultException("The injected monotonic clock moved backwards.");
            }

            _lastMonotonic = now;
            return now >= budget.Deadline;
        }

        private AdvanceReport BuildReport(int turns)
        {
            var awaitingCompletion = _active != null && _active.State == InteractionState.WaitingCompletion;
            _mailbox.ReadDepths(out var controlDepth, out var publicationDepth, out var submissionDepth);
            var workRemaining = controlDepth > 0 || submissionDepth > 0 || (!_tornDown && (publicationDepth > 0 || _stalledAdmissions.Count > 0 || _committingEvidence.Count > 0 || _recordingEvidenceQueue.Count > 0 || _deferredSnapshots.Count > 0 || (_recordingPhase != RecordingPhase.NotRecording && _recordingPhase != RecordingPhase.Active) || (_recordingPhase == RecordingPhase.Active && _recordingCoordinator!.CloseRequested.HasValue) || (!awaitingCompletion && (_admitted.Count > 0 || _active != null))));
            return new AdvanceReport(turns, workRemaining, controlDepth, publicationDepth, submissionDepth, awaitingCompletion, awaitingFramePhase: null);
        }

        private bool ProcessSubmission(SubmissionMessage message)
        {
            var submission = message.Request;
            if (_tornDown)
            {
                Reject(submission, OutcomeReason.InstanceMismatch);
                return true;
            }

            if (!_options.TryResolveDomain(submission.Context.Principal, out var domain) || !TryResolveVisibleTarget(submission.Target, domain, out var record))
            {
                Reject(submission, OutcomeReason.TargetNotFound);
                return true;
            }

            if (!_capabilities.TryGetValue(submission.Capability, out var descriptor) || !record.Availability.ContainsKey(submission.Capability))
            {
                Reject(submission, OutcomeReason.CapabilityUnavailable);
                return true;
            }

            if (_gated && !string.Equals(domain, _gateHolder, StringComparison.Ordinal))
            {
                if (submission.Context.Provenance == Provenance.HumanDirected)
                {
                    Emit(EventKind.HumanIntentBlocked, EventCausation.None, operation: submission.OperationId!.Value);
                }

                Reject(submission, new OutcomeReason("AdmissionGated"));
                return true;
            }

            if ((_recordingPhase == RecordingPhase.Active || _recordingPhase == RecordingPhase.ClosingDraining) && _recordingCoordinator!.AdmissionPolicy == RecordingAdmissionPolicy.RefuseUnkeyedTargets && record.Registration.AuthorKey == null)
            {
                Reject(submission, new OutcomeReason("UnkeyedTarget"));
                return true;
            }

            CanonicalInvocation canonical;
            try
            {
                canonical = InvocationCanonicalizer.Canonicalize(submission.Capability, new ResolvedTarget(record.Id, record.Registration.AuthorKey), submission.Payload, descriptor.Arguments, _options.RedactionKey);
            }
            catch (ArgumentException)
            {
                Reject(submission, new OutcomeReason("MalformedArguments"));
                return true;
            }

            if (_recoveryIndex.TryGetPending(submission.OperationId!.Value, out var pendingEntry))
            {
                if (pendingEntry.SemanticDigest.Equals(canonical.SemanticDigest))
                {
                    submission.Observer?.OnAccepted(submission.OperationId!.Value);
                }
                else
                {
                    Reject(submission, OutcomeReason.OperationIdConflict);
                }

                return true;
            }

            if (_recoveryIndex.TryGetTerminal(submission.OperationId!.Value, out var terminalEntry))
            {
                if (terminalEntry.SemanticDigest.Equals(canonical.SemanticDigest))
                {
                    submission.Observer?.OnAccepted(submission.OperationId!.Value);
                }
                else
                {
                    Reject(submission, OutcomeReason.OperationIdConflict);
                }

                return true;
            }

            if (_recoveryIndex.AtCapacity)
            {
                Reject(submission, OutcomeReason.CapacityExhausted);
                return true;
            }

            var resolvedTarget = new ResolvedTarget(record.Id, record.Registration.AuthorKey);
            var invocation = new CapabilityInvocation(submission.Capability, submission.Target, canonical.ArgumentDigest);
            var order = (_logicalOrderCounter + 1);
            if (!_coordinatorIsNoOp)
            {
                var recorded = InvocationCanonicalizer.Project(submission.Capability, submission.Payload, descriptor.Arguments, _options.RedactionKey);
                switch (_coordinator.PrepareAdmission(new AdmissionEvidence(submission.OperationId!.Value, order, canonical.SemanticDigest, invocation, recorded, resolvedTarget, submission.Context)))
                {
                    case EvidenceReadiness.Pending:
                        return false;
                    case EvidenceReadiness.Fault:
                        Reject(submission, new OutcomeReason("EvidenceUnavailable"));
                        return true;
                }
            }

            _logicalOrderCounter++;
            _recoveryIndex.RegisterPending(submission.OperationId!.Value, canonical.SemanticDigest, submission.Context.Principal, order);
            var interaction = new Interaction(submission.OperationId!.Value, order, canonical.SemanticDigest, invocation, submission.Payload, submission.Context, domain, record.Id, descriptor);
            if (message.CancelRequested)
            {
                interaction.CancellationRequested = true;
                interaction.CancelRequestedOrder = order;
            }

            _admitted.Enqueue(interaction);
            PublishStatus();
            submission.Observer?.OnAccepted(submission.OperationId!.Value);
            Emit(EventKind.Admitted, CausationOf(submission.Context), operation: submission.OperationId!.Value, logicalOrder: order);
            return true;
        }

        private void Reject(InvocationRequest submission, OutcomeReason reason)
        {
            submission.Observer?.OnRejected(submission.OperationId!.Value, reason);
        }

        private bool TryResolveVisibleTarget(TargetReference target, string domain, out NodeRecord record)
        {
            var resolved = target.Kind == TargetReferenceKind.AuthorKey ? _nodeStore.TryResolveByKey(target.Key, out record) : _nodeStore.TryResolveLive(target.Node, out record);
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

        private static EventCausation CausationOf(InvocationContext envelope)
        {
            var continuation = envelope.Causality.Continuation;
            return continuation.HasValue ? EventCausation.OfOperation(continuation.Value.ParentOperationId) : EventCausation.None;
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

            // 解決し直す。キューに入っている間にノードが変わっているかもしれないため
            if (!_nodeStore.TryResolveLive(interaction.Target, out var record) || !record.Registration.Exposure.IsVisibleTo(interaction.Domain))
            {
                Terminate(interaction, TerminalDetails.Rejected(OutcomeReason.TargetNotFound));
                return true;
            }

            if (!record.Availability.TryGetValue(interaction.Descriptor.Capability, out var available) || !available)
            {
                Terminate(interaction, TerminalDetails.Rejected(OutcomeReason.CapabilityUnavailable));
                return true;
            }

            if (interaction.Descriptor.Precondition != null)
            {
                var reader = PinReader(interaction.Domain);
                var result = DeterministicPredicateEvaluator.Evaluate(interaction.Descriptor.Precondition, reader, PredicateStructuralBounds.Default);
                if (result.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    Terminate(interaction, TerminalDetails.Rejected(OutcomeReason.PreconditionFailed));
                    return true;
                }
            }

            interaction.State = InteractionState.Invoking;
            Emit(EventKind.StateTransition, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, logicalOrder: interaction.Order, detailCode: "Invoking");
            return true;
        }

        private bool StepInvoking(Interaction interaction)
        {
            if (interaction.CancellationRequested)
            {
                Terminate(interaction, TerminalDetails.Cancelled(CancellationPhase.BeforeEffect));
                return true;
            }

            switch (_coordinator.PrepareDispatch(new DispatchEvidence(interaction.Request, interaction.Order, _nodeStore.Revision)))
            {
                case EvidenceReadiness.Pending:
                    return false;
                case EvidenceReadiness.Fault:
                    Terminate(interaction, TerminalDetails.Faulted(OutcomeReason.EvidenceUnavailable, effectPermitted: false, effectStarted: false));
                    return true;
            }

            interaction.EffectPermitted = true;
            Emit(EventKind.SideEffectDispatched, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, logicalOrder: interaction.Order);

            SideEffectResolution resolution;
            _executingEffect = true;
            try
            {
                resolution = _executor!.Execute(new SideEffectRequest(interaction.Request, interaction.Invocation, interaction.Payload!, interaction.Target, interaction.Descriptor.CompletionProfile));
            }
            catch (Exception)
            {
                interaction.EffectStarted = true;
                Terminate(interaction, TerminalDetails.Faulted(new OutcomeReason("ExecutorFault"), effectPermitted: true, effectStarted: true));
                return true;
            }
            finally
            {
                _executingEffect = false;
            }

            if (resolution == null)
            {
                interaction.EffectStarted = true;
                Terminate(interaction, TerminalDetails.Faulted(new OutcomeReason("ExecutorFault"), effectPermitted: true, effectStarted: true));
                return true;
            }

            if (resolution.Kind == SideEffectResolutionKind.Rejected)
            {
                Terminate(interaction, TerminalDetails.Faulted(resolution.FaultCode, effectPermitted: true, effectStarted: false));
                return true;
            }

            interaction.EffectStarted = true;
            if (resolution.Kind == SideEffectResolutionKind.Accepted)
            {
                interaction.State = InteractionState.WaitingCompletion;
                return true;
            }

            interaction.Completion = new SideEffectCompletion(interaction.Request, resolution);
            interaction.Fenced = true;
            interaction.State = InteractionState.Observing;
            return true;
        }

        private bool StepWaitingCompletion(Interaction interaction)
        {
            if (interaction.Completion != null && interaction.Fenced)
            {
                interaction.State = InteractionState.Observing;
                return true;
            }

            if (interaction.CancellationRequested && !interaction.CancellationDelivered)
            {
                interaction.CancellationDelivered = true;
                _executor!.RequestCancel(interaction.Request);
                return true;
            }

            return false;
        }

        private bool StepObserving(Interaction interaction)
        {
            var completion = interaction.Completion!;
            switch (completion.Resolution.Kind)
            {
                case SideEffectResolutionKind.Faulted:
                    Terminate(interaction, TerminalDetails.Faulted(completion.Resolution.FaultCode, effectPermitted: true, effectStarted: true));
                    return true;

                case SideEffectResolutionKind.Cancelled:
                    Terminate(interaction, TerminalDetails.Cancelled(completion.Resolution.CancellationPhase, completion.Resolution.CancellationDisposition));
                    return true;
            }

            if (interaction.Descriptor.Postcondition != null)
            {
                var reader = PinReader(_options.RecordDomain);
                var result = DeterministicPredicateEvaluator.Evaluate(interaction.Descriptor.Postcondition, reader, PredicateStructuralBounds.Default);
                switch (result.Outcome.Kind)
                {
                    case PredicateEvaluationKind.False:
                        Terminate(interaction, TerminalDetails.Faulted(OutcomeReason.CompletionPostconditionNotSatisfied, effectPermitted: true, effectStarted: true, postcondition: PostconditionResult.False));
                        return true;
                    case PredicateEvaluationKind.Unevaluable:
                        Terminate(interaction, TerminalDetails.Faulted(OutcomeReason.CompletionPostconditionNotSatisfied, effectPermitted: true, effectStarted: true, postcondition: PostconditionResult.Unknown));
                        return true;
                }
            }

            Terminate(interaction, TerminalDetails.Succeeded(interaction.Descriptor.Postcondition != null ? PostconditionResult.Satisfied : (PostconditionResult?)null));
            return true;
        }

        private void Terminate(Interaction interaction, TerminalDetails details)
        {
            _recoveryIndex.CommitTerminal(interaction.Request, details.Outcome, details.RejectionReason, _currentLogicalNow);
            PublishStatus();

            CaptureAfterBasis(interaction);

            var continuations = details.Outcome == InteractionOutcome.Rejected ? ImmutableArray<ContinuationRequest>.Empty : interaction.Completion?.Continuations ?? ImmutableArray<ContinuationRequest>.Empty;
            var commitments = ImmutableArray<PendingContinuation>.Empty;
            if (continuations.Length > 0)
            {
                var overLimit = continuations.Length > _options.Limits.MaxContinuationsPerParent;
                if (overLimit || !TryComputeCommitments(interaction, continuations, out commitments))
                {
                    Emit(EventKind.TerminalCommitted, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, detailCode: overLimit ? "ContinuationLimitExceeded" : "PendingContinuationFailed");
                    continuations = ImmutableArray<ContinuationRequest>.Empty;
                    commitments = ImmutableArray<PendingContinuation>.Empty;
                }
            }

            CancellationEvidence? cancellation = null;
            if (details.CancellationPhase.HasValue)
            {
                var observed = (_logicalOrderCounter);
                cancellation = new CancellationEvidence(interaction.CancelRequestedOrder ?? observed, observed, details.CancellationPhase.Value, details.CancellationDisposition ?? PreEffectDisposition, interaction.EffectPermitted, interaction.EffectStarted);
            }

            interaction.Payload = null;
            interaction.PendingTerminal = new TerminalEvidence(interaction.Request, interaction.Order, details.Outcome, interaction.EffectPermitted, interaction.EffectStarted, details.RejectionReason, details.FaultCode, cancellation, details.Postcondition, details.Outcome == InteractionOutcome.Succeeded ? interaction.Completion!.Resolution.CompletionEvidence : null, _nodeStore.Revision, continuations, commitments);
            interaction.State = InteractionState.CommittingEvidence;
            if (!TryCommitEvidence(interaction) && !ReferenceEquals(_active, interaction))
            {
                _committingEvidence.Add(interaction);
            }
        }

        private bool TryCommitEvidence(Interaction interaction)
        {
            var answer = _coordinator.CommitTerminal(interaction.PendingTerminal!);
            if (answer == EvidenceReadiness.Pending)
            {
                return false;
            }

            if (answer == EvidenceReadiness.Fault)
            {
                Emit(EventKind.TerminalCommitted, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, logicalOrder: interaction.Order, detailCode: "RecordingCommitFault");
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
            if (_afterBases.TryGetValue(interaction.Request, out var retainedBasis))
            {
                _afterBases.Remove(interaction.Request);
                _stateStore.Release(_options.RecordDomain, retainedBasis.Canonical.ContentDigest, LeaseOwner.Of(interaction.Request));
            }

            var evidence = interaction.PendingTerminal!;
            Emit(EventKind.TerminalCommitted, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, logicalOrder: interaction.Order, detailCode: evidence.Outcome.ToString());
            interaction.State = InteractionState.Terminal;
            if (ReferenceEquals(_active, interaction))
            {
                _active = null;
            }

            if (evidence.Continuations.Length > 0 && evidence.Outcome != InteractionOutcome.Rejected)
            {
                AdmitContinuations(interaction, evidence.Continuations);
            }
        }

        private bool TryComputeCommitments(Interaction parent, ImmutableArray<ContinuationRequest> continuations, out ImmutableArray<PendingContinuation> commitments)
        {
            commitments = ImmutableArray<PendingContinuation>.Empty;
            if (!_options.TryResolveDomain(parent.Envelope.Principal, out var domain))
            {
                return false;
            }

            var computed = new PendingContinuation[continuations.Length];
            var fingerprints = new Digest[continuations.Length];
            for (var ordinal = 0; ordinal < continuations.Length; ordinal++)
            {
                var continuation = continuations[ordinal];
                try
                {
                    if (!TryResolveVisibleTarget(continuation.Target, domain, out var childRecord) || !_capabilities.TryGetValue(continuation.Capability, out var childDescriptor))
                    {
                        return false;
                    }

                    fingerprints[ordinal] = InvocationCanonicalizer.Canonicalize(continuation.Capability, new ResolvedTarget(childRecord.Id, childRecord.Registration.AuthorKey), continuation.Payload, childDescriptor.Arguments, _options.RedactionKey).SemanticDigest;
                }
                catch (ArgumentException)
                {
                    return false;
                }

                computed[ordinal] = new PendingContinuation(ordinal, fingerprints[ordinal]);
            }

            parent.CommittedChildFingerprints = fingerprints;
            commitments = ImmutableArray.CreateRange(computed);
            return true;
        }

        private void AdmitContinuations(Interaction parent, ImmutableArray<ContinuationRequest> continuations)
        {
            var fingerprints = parent.CommittedChildFingerprints!;
            for (var ordinal = 0; ordinal < continuations.Length; ordinal++)
            {
                var continuation = continuations[ordinal];
                var childRequest = new OperationId("continuation-" + parent.Order.ToString(CultureInfo.InvariantCulture) + "-" + ordinal.ToString(CultureInfo.InvariantCulture));

                var childFingerprint = fingerprints[ordinal];
                var envelope = new InvocationContext(parent.Envelope.Principal, parent.Envelope.Origin, Provenance.Automation, Causality.OfContinuation(new ContinuationLink(parent.Request, ordinal, childFingerprint)));
                var submission = new InvocationRequest(continuation.Capability, continuation.Target, continuation.Payload, envelope, childRequest, observer: null);
                var childMessage = new SubmissionMessage(submission, childRequest, humanPriority: false);
                if (!ProcessSubmission(childMessage))
                {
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

            if (!(message is ObservedExternalMessage))
            {
                DrainRecordingEvidence();
            }

            switch (message)
            {
                case CancelMessage cancel:
                    ProcessCancel(cancel.OperationId);
                    break;
                case FenceMessage fence:
                    ProcessFence(fence.OperationId);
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

            if (!_options.TryResolveDomain(message.Principal, out var domain) || !_viewContracts.TryGetValue((message.ViewId, message.ViewVersion), out var descriptor) || (descriptor.Family == ViewFamily.Record) != string.Equals(domain, _options.RecordDomain, StringComparison.Ordinal))
            {
                message.Observer.OnRefused(message.Operation, "ViewUnavailable");
                return;
            }

            if (!IsRequestableScope(message.Scope, descriptor, domain))
            {
                message.Observer.OnRefused(message.Operation, "ViewUnavailable");
                return;
            }

            if (_pinnedSnapshots.Count + _deferredSnapshots.Count >= _options.Limits.MaxPinnedSnapshots)
            {
                message.Observer.OnRefused(message.Operation, "CapacityExhausted");
                return;
            }

            var effective = string.Equals(message.Scope, descriptor.Scope, StringComparison.Ordinal) ? descriptor : new ViewContractDescriptor(descriptor.ViewId, descriptor.Family, message.Scope, descriptor.MaxNodes, descriptor.MaxFieldBytes, descriptor.IncludeKeylessNodes, descriptor.Version);
            var budget = new ObservationBudget(Math.Min(_pumpObservationBytesRemaining, _options.Limits.MaxMaterializationBytes), Math.Min(_pumpObservationNodesRemaining, _options.Limits.MaxMaterializationNodes));
            var partialBudget = _pumpObservationBytesRemaining < _options.Limits.ObservationBudgetBytes || _pumpObservationNodesRemaining < _options.Limits.ObservationBudgetNodes;
            var result = ObservationProjector.Project(_nodeStore, _sourceTable, effective, domain, _currentLogicalNow, budget, _options.Limits.MaxObservationFieldBytes, _options.Limits.MaxCoverageEntries, _projectionScratch);
            if (result.Truncated && partialBudget)
            {
                _deferredSnapshots.Enqueue(message);
                return;
            }

            _pumpObservationBytesRemaining = Math.Max(0, _pumpObservationBytesRemaining - result.ApproximateBytes);
            _pumpObservationNodesRemaining = Math.Max(0, _pumpObservationNodesRemaining - result.Snapshot.Nodes.Length);

            var contentDigest = default(Digest);
            if (_options.DeterministicStateCodec != null)
            {
                try
                {
                    var canonical = _options.DeterministicStateCodec.Encode(result.Snapshot);
                    if (_stateStore.TryPut(domain, canonical.ContentDigest, result.Snapshot, canonical.Length) == PutAnswer.Retained)
                    {
                        _stateStore.TryPin(domain, canonical.ContentDigest, LeaseOwner.Of(message.Operation));
                        contentDigest = canonical.ContentDigest;
                    }
                }
                catch (Exception ex)
                {
                    _codecFailure(_logger, ex.Message, ex);
                    Emit(EventKind.StateTransition, EventCausation.None, detailCode: "SnapshotUnaddressed");
                }
            }

            var pinned = new PinnedSnapshot(contentDigest.IsDefault ? result.Snapshot : result.Snapshot.WithContentDigest(contentDigest));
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
                _stateStore.Release(pinned.Snapshot.Basis.Domain, pinned.Snapshot.ContentDigest, LeaseOwner.Of(operation));
            }
        }

        private RecordedObservation MaterializeRecord(ViewContractDescriptor descriptor, ObservationBudget budget, out ProjectionResult projection)
        {
            projection = ObservationProjector.Project(_nodeStore, _sourceTable, descriptor, _options.RecordDomain, _currentLogicalNow, budget, _options.Limits.MaxObservationFieldBytes, _options.Limits.MaxCoverageEntries, _projectionScratch);
            var canonical = _options.DeterministicStateCodec!.Encode(projection.Snapshot);
            return new RecordedObservation(projection.Snapshot.WithContentDigest(canonical.ContentDigest), canonical);
        }

        private ObservationBudget MaterializationCeiling() => new ObservationBudget(_options.Limits.MaxMaterializationBytes, _options.Limits.MaxMaterializationNodes);

        private ViewContractDescriptor KernelRecordDescriptor() => new ViewContractDescriptor(_kernelView.Id, ViewFamily.Record, ViewContractDescriptor.RootScope, _options.Limits.MaxMaterializationNodes, _options.Limits.MaxObservationFieldBytes, includeKeylessNodes: false, _kernelView.Version);

        private ViewContractDescriptor AfterBasisDescriptor()
        {
            if (_recordingPhase != RecordingPhase.Active && _recordingPhase != RecordingPhase.ClosingDraining)
            {
                return KernelRecordDescriptor();
            }

            var registered = _viewContracts[(_recordingRequest!.RecordViewId, _recordingRequest!.RecordViewVersion)];
            return string.Equals(_recordingRequest.Scope, registered.Scope, StringComparison.Ordinal) ? registered : new ViewContractDescriptor(registered.ViewId, registered.Family, _recordingRequest.Scope, registered.MaxNodes, registered.MaxFieldBytes, registered.IncludeKeylessNodes, registered.Version);
        }

        private void CaptureAfterBasis(Interaction interaction)
        {
            if (_options.DeterministicStateCodec == null || _afterBases.ContainsKey(interaction.Request))
            {
                return;
            }

            RecordedObservation materialization;
            try
            {
                materialization = MaterializeRecord(AfterBasisDescriptor(), MaterializationCeiling(), out _);
            }
            catch (Exception ex)
            {
                _codecFailure(_logger, ex.Message, ex);
                Emit(EventKind.StateTransition, EventCausation.OfOperation(interaction.Request), operation: interaction.Request, detailCode: "AfterBasisUnavailable");
                return;
            }

            _afterBases[interaction.Request] = materialization;

            if (_stateStore.TryPut(_options.RecordDomain, materialization.Canonical.ContentDigest, materialization.Snapshot, materialization.Canonical.Length) == PutAnswer.Retained)
            {
                _stateStore.TryPin(_options.RecordDomain, materialization.Canonical.ContentDigest, LeaseOwner.Of(interaction.Request));
            }
        }

        private void NoteRevisionCause(long? cause)
        {
            _lastCauseRevision = _nodeStore.Revision;
            _lastCause = cause;
        }

        private long? EffectWindowOrder() => _active != null && _active.EffectStarted ? _active.Order : (long?)null;

        private void RunCheckpointFeed(AdvanceBudget budget)
        {
            if (_options.DeterministicStateCodec == null || DeadlinePassed(budget))
            {
                return;
            }

            var current = _nodeStore.Revision;
            if (current == _timelineObservedRevision)
            {
                return;
            }

            if (_pumpObservationBytesRemaining <= 0 || _pumpObservationNodesRemaining <= 0)
            {
                _timelineGapPending = true;
                return;
            }

            RecordedObservation materialization;
            ProjectionResult projection;
            try
            {
                materialization = MaterializeRecord(KernelRecordDescriptor(), new ObservationBudget(Math.Min(_pumpObservationBytesRemaining, _options.Limits.MaxMaterializationBytes), Math.Min(_pumpObservationNodesRemaining, _options.Limits.MaxMaterializationNodes)), out projection);
            }
            catch (Exception ex)
            {
                _codecFailure(_logger, ex.Message, ex);
                Emit(EventKind.StateTransition, EventCausation.None, detailCode: "CheckpointUnavailable");
                _timelineGapPending = true;
                _timelineObservedRevision = current;
                return;
            }

            _pumpObservationBytesRemaining = Math.Max(0, _pumpObservationBytesRemaining - projection.ApproximateBytes);
            _pumpObservationNodesRemaining = Math.Max(0, _pumpObservationNodesRemaining - projection.Snapshot.Nodes.Length);
            if (projection.Truncated)
            {
                _timelineGapPending = true;
                return;
            }

            var causingOrder = _lastCauseRevision == current ? _lastCause : null;
            var entry = new TimelineEntry(_timelineSequence++, current, materialization.Canonical.ContentDigest, _kernelView.Id, _options.RecordDomain, ViewContractDescriptor.RootScope, causingOrder, _timelineGapPending, _kernelView.Version);
            if (!_timeline.TryAppend(entry, materialization.Snapshot, materialization.Canonical.Length))
            {
                _timelineGapPending = true;
                _timelineObservedRevision = current;
                return;
            }

            _timelineGapPending = false;
            _timelineObservedRevision = current;
        }

        private bool IsRequestableScope(string requestedScope, ViewContractDescriptor descriptor, string domain)
        {
            if (string.Equals(requestedScope, descriptor.Scope, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(requestedScope, ViewContractDescriptor.RootScope, StringComparison.Ordinal))
            {
                return false;
            }

            return _nodeStore.TryResolveByKey((requestedScope), out var record) && record.Registration.Exposure.IsVisibleTo(domain) && ObservationProjector.IsInScope(_nodeStore, record, descriptor.Scope);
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
                    openRecording.Observer?.OnOpenRefused(openRecording.Operation, "TornDown");
                    break;
                case CloseRecordingMessage closeRecording:
                    closeRecording.Observer?.OnFailed(closeRecording.Operation, "TornDown");
                    break;
                case AssertionMessage assertion:
                {
                    var results = new List<PredicateEvaluationResult>();
                    foreach (var _ in assertion.Batch.Predicates)
                    {
                        results.Add(new PredicateEvaluationResult(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.Incomplete), ImmutableArray<ClauseEvaluation>.Empty));
                    }

                    assertion.Batch.Observer.OnEvaluated(ImmutableArray.CreateRange(results));
                    break;
                }

                case FenceMessage fence:
                    EmitProtocolViolation(fence.OperationId, "FenceRejected");
                    break;
                case CompletionMessage completion:
                    EmitProtocolViolation(completion.Completion.OperationId, "CompletionRejected");
                    break;
                case SnapshotRequestMessage snapshotRequest:
                    snapshotRequest.Observer.OnRefused(snapshotRequest.Operation, "TornDown");
                    break;
            }
        }

        private void ProcessCancel(OperationId request)
        {
            if (_active != null && _active.Request.Equals(request))
            {
                _active.CancellationRequested = true;
                if (!_active.CancelRequestedOrder.HasValue)
                {
                    _active.CancelRequestedOrder = (_logicalOrderCounter);
                }

                if (_active.State == InteractionState.Validating || (_active.State == InteractionState.Invoking && !_active.EffectPermitted))
                {
                    Terminate(_active, TerminalDetails.Cancelled(CancellationPhase.BeforeEffect));
                }

                return;
            }

            foreach (var queued in _admitted)
            {
                if (queued.Request.Equals(request))
                {
                    queued.CancellationRequested = true;
                    if (!queued.CancelRequestedOrder.HasValue)
                    {
                        queued.CancelRequestedOrder = (_logicalOrderCounter);
                    }

                    return;
                }
            }

            foreach (var stalled in _stalledAdmissions)
            {
                if (stalled.OperationId.Equals(request))
                {
                    stalled.CancelRequested = true;
                    return;
                }
            }
        }

        private void ProcessFence(OperationId operationId)
        {
            if (!IsLiveOperation(operationId) || _active!.Fenced)
            {
                EmitProtocolViolation(operationId, "FenceRejected");
                return;
            }

            _active.Fenced = true;
            Emit(EventKind.SideEffectFenceReached, EventCausation.OfOperation(_active.Request), operation: _active.Request, logicalOrder: _active.Order);
        }

        private void ProcessCompletion(SideEffectCompletion completion)
        {
            if (!IsLiveOperation(completion.OperationId) || _active!.Completion != null)
            {
                EmitProtocolViolation(completion.OperationId, "CompletionRejected");
                return;
            }

            if (completion.Resolution.Kind == SideEffectResolutionKind.Succeeded)
            {
                var evidence = completion.Resolution.CompletionEvidence;
                if (!string.Equals(evidence.Profile, _active.Descriptor.CompletionProfile, StringComparison.Ordinal) || (IsStandardProfile(evidence.Profile) && evidence.Kind.Value != evidence.Profile))
                {
                    EmitProtocolViolation(completion.OperationId, "CompletionRejected");
                    return;
                }
            }

            _active.Completion = completion;
            if (FenceEntailedBy(_active.Descriptor.CompletionProfile))
            {
                _active.Fenced = true;
            }
        }

        private static bool FenceEntailedBy(string profile)
        {
            return profile == "Applied" || profile == "FrameCommitted" || profile == "PostconditionSatisfied";
        }

        private static bool IsStandardProfile(string profile)
        {
            return profile == "Applied" || profile == "FrameCommitted" || profile == "PostconditionSatisfied" || profile == "AdapterAcknowledged";
        }

        private bool IsLiveOperation(OperationId operationId)
        {
            return !_tornDown && _active != null && _active.EffectPermitted && _active.Request.Equals(operationId);
        }

        private void EmitProtocolViolation(OperationId operationId, string detail)
        {
            Emit(EventKind.StateTransition, operationId.IsDefault ? EventCausation.None : EventCausation.OfOperation(operationId), detailCode: detail);
        }

        private void ProcessObservedExternal(ObservedExternalReport report)
        {
            var intersecting = _active != null && _active.EffectStarted && _active.State != InteractionState.Terminal;
            if (intersecting)
            {
                _active!.Contaminated = true;
            }

            _nodeStore.AdvanceRevision();
            NoteRevisionCause(null);
            Emit(intersecting ? EventKind.ContaminationObserved : new EventKind("ObservedExternal"), EventCausation.OfExternal(report.SourceHint), operation: intersecting ? _active!.Request : (OperationId?)null, revision: _nodeStore.Revision);
            AccumulateExternalBarrier(report.SourceHint, intersecting ? _active!.Request : (OperationId?)null);
        }

        private void ProcessRegistration(RegistrationMessage message)
        {
            var revisionBefore = _nodeStore.Revision;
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
                        receipt = RegistrationReceipt.Failure("Duplicatestring");
                    }

                    break;
                case RegistrationMessage.Operation.Unregister:
                    receipt = _nodeStore.TryUnregister(message.Node) ? RegistrationReceipt.Success(null) : RegistrationReceipt.Failure("UnknownNode");
                    break;
                case RegistrationMessage.Operation.UpdateAttributes:
                    receipt = _nodeStore.TryUpdateAttributes(message.Node, message.Updates!.Value) ? RegistrationReceipt.Success(null) : RegistrationReceipt.Failure("UpdateRefused");
                    break;
                default:
                    receipt = _nodeStore.TrySetAvailability(message.Node, message.Capability, message.Available) ? RegistrationReceipt.Success(null) : RegistrationReceipt.Failure("UnknownCapability");
                    break;
            }

            if (_nodeStore.Revision != revisionBefore)
            {
                NoteRevisionCause(EffectWindowOrder());
            }

            message.Observer?.OnCompleted(receipt);
        }

        private void ProcessArmWait(ArmWaitMessage message)
        {
            if (_waits.Count >= _options.Limits.MaxArmedWaits || !_options.TryResolveDomain(message.Principal, out var domain))
            {
                message.Observer.OnResolved(message.Operation, PredicateResolution.Faulted);
                return;
            }

            var definition = message.Definition;
            Emit(EventKind.PredicateArmed, EventCausation.None, operation: message.Operation);
            var recordedArm = RecordWaitArmed(message.Operation, message.Predicate, definition);
            var entry = new WaitEntry(message.Operation, message.Predicate, definition, domain, message.TimeoutAtLogicalTime, message.Observer, recordedArm);
            var result = DeterministicPredicateEvaluator.Evaluate(definition, PinReader(domain), PredicateStructuralBounds.Default);
            if (result.Outcome.Kind == PredicateEvaluationKind.Satisfied)
            {
                RecordWaitResolved(message.Operation, PredicateResolution.Satisfied, recordedArm, definition);
                Emit(EventKind.PredicateResolved, EventCausation.None, operation: message.Operation);
                message.Observer.OnResolved(message.Operation, PredicateResolution.Satisfied);
                return;
            }

            if (message.TimeoutAtLogicalTime <= _currentLogicalNow)
            {
                RecordWaitResolved(message.Operation, PredicateResolution.TimedOut, recordedArm, definition);
                Emit(EventKind.PredicateResolved, EventCausation.None, operation: message.Operation);
                message.Observer.OnResolved(message.Operation, PredicateResolution.TimedOut);
                return;
            }

            _waits.Add(message.Operation, entry);
            _waitDeadlines.Add(message.Operation, message.TimeoutAtLogicalTime);
        }

        private bool RecordWaitArmed(OperationId operation, RecordedPredicateDescriptor predicate, PredicateDefinition definition)
        {
            if (_recordingPhase != RecordingPhase.Active)
            {
                return false;
            }

            var operands = PredicateCanonicalizer.DigestOf(definition);
            return OfferRecordingEvidence(new WaitArmedEvidence(operation, predicate, operands, PredicateCanonicalizer.SemanticDigestOf(predicate, operands), _recordingRequest!.RecordViewId, _recordingRequest.RecordViewVersion, _recordingRequest.Scope, Causality.Root(), _recordingViewSequence++)) != EvidenceReadiness.Fault;
        }

        private void RecordWaitResolved(OperationId operation, PredicateResolution resolution, bool recordedArm, PredicateDefinition definition)
        {
            if (!recordedArm || (_recordingPhase != RecordingPhase.Active && _recordingPhase != RecordingPhase.ClosingDraining))
            {
                return;
            }

            if (!Recording.TryCaptureView(_recordingRequest!.RecordViewId, _recordingRequest.RecordViewVersion, _recordingRequest.Scope, null, out var witness, out _))
            {
                DegradeRecording(OutcomeReason.SinkFault);
                return;
            }

            if (resolution == PredicateResolution.Satisfied)
            {
                var confirmation = DeterministicPredicateEvaluator.Evaluate(definition, new ObservationSnapshotLookup(witness!.Snapshot), PredicateStructuralBounds.Default);
                if (confirmation.Outcome.Kind != PredicateEvaluationKind.Satisfied)
                {
                    DegradeRecording(new OutcomeReason("RecordExposure"));
                }
            }

            if (Recording.TryLease(witness!, _recordingOperation) != LeaseAnswer.Retained)
            {
                DegradeRecording(OutcomeReason.SizeLimit);
                return;
            }

            OfferRecordingEvidence(new WaitResolvedEvidence(operation, resolution, witness!, _recordingViewSequence++));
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
            while (_waitDeadlines.TryPopExpired(_currentLogicalNow, out var operation))
            {
                ResolveWait(operation, PredicateResolution.TimedOut);
            }
        }

        private void ReevaluateWaitsIfRevisionAdvanced()
        {
            var revision = _nodeStore.Revision;
            if (revision == _lastWaitEvaluationRevision || _waits.Count == 0)
            {
                _lastWaitEvaluationRevision = revision;
                return;
            }

            _lastWaitEvaluationRevision = revision;

            Dictionary<string, ObservationSnapshotLookup>? sharedReaders = null;
            List<OperationId>? satisfied = null;
            foreach (var pair in _waits)
            {
                var result = DeterministicPredicateEvaluator.Evaluate(pair.Value.Definition, WaitEvaluationReader(pair.Value.Domain, ref sharedReaders), PredicateStructuralBounds.Default);
                if (result.Outcome.Kind == PredicateEvaluationKind.Satisfied)
                {
                    (satisfied ??= new List<OperationId>()).Add(pair.Key);
                }
                else if (pair.Value.RecordedArm && _recordingPhase == RecordingPhase.Active)
                {
                    _recordingCoordinator!.OfferWaitPoll(new WaitPollEvidence(pair.Key, pair.Value.Predicate, (revision)));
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

        private ObservationSnapshotLookup WaitEvaluationReader(string domain, ref Dictionary<string, ObservationSnapshotLookup>? sharedReaders)
        {
            var sampledExposed = string.Equals(domain, _options.RecordDomain, StringComparison.Ordinal) ? _sampledVisibleToRecord : _sampledVisibleToAgent;
            if (sampledExposed)
            {
                return PinReader(domain);
            }

            sharedReaders ??= new Dictionary<string, ObservationSnapshotLookup>();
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
                    results.Add(new PredicateEvaluationResult(PredicateEvaluationOutcome.Unevaluable(OutcomeReason.OutOfScope), ImmutableArray<ClauseEvaluation>.Empty));
                }
            }
            else if (_recordingPhase == RecordingPhase.Active && !batch.DiagnosticOnly)
            {
                ProcessRecordedAssertions(batch, results);
            }
            else
            {
                var reader = PinReader(domain);
                foreach (var assertion in batch.Predicates)
                {
                    results.Add(DeterministicPredicateEvaluator.Evaluate(assertion.Definition, reader, PredicateStructuralBounds.Default));
                    Emit(EventKind.AssertionEvaluated, EventCausation.None);
                }
            }

            batch.Observer.OnEvaluated(ImmutableArray.CreateRange(results));
        }

        private void ProcessRecordedAssertions(AssertionBatch batch, List<PredicateEvaluationResult> results)
        {
            if (!Recording.TryCaptureView(_recordingRequest!.RecordViewId, _recordingRequest.RecordViewVersion, _recordingRequest.Scope, null, out var snapshot, out _))
            {
                snapshot = null;
            }

            if (snapshot == null)
            {
                foreach (var _ in batch.Predicates)
                {
                    results.Add(new PredicateEvaluationResult(PredicateEvaluationOutcome.Unevaluable(new OutcomeReason("EvidenceUnavailable")), ImmutableArray<ClauseEvaluation>.Empty));
                }

                DegradeRecording(OutcomeReason.SinkFault);
                return;
            }

            var lookup = new ExposureTrackingLookup(new ObservationSnapshotLookup(snapshot.Snapshot));
            foreach (var assertion in batch.Predicates)
            {
                lookup.ResetExposure();
                var result = DeterministicPredicateEvaluator.Evaluate(assertion.Definition, lookup, PredicateStructuralBounds.Default);
                if (lookup.OutOfScopeReferenced)
                {
                    results.Add(new PredicateEvaluationResult(PredicateEvaluationOutcome.Unevaluable(new OutcomeReason("RecordExposure")), ImmutableArray<ClauseEvaluation>.Empty));
                    Emit(EventKind.AssertionEvaluated, EventCausation.None, detailCode: "RecordExposureRefused");
                    continue;
                }

                results.Add(result);
                Emit(EventKind.AssertionEvaluated, EventCausation.None);
                if (Recording.TryLease(snapshot, _recordingOperation) != LeaseAnswer.Retained)
                {
                    DegradeRecording(OutcomeReason.SizeLimit);
                    continue;
                }

                OfferRecordingEvidence(new AssertionEvidence(InstanceId, snapshot.Snapshot.Basis.Revision, _recordingRequest.RecordViewId, _recordingRequest.RecordViewVersion, BootstrapStateSourceTableVersion, _recordingRequest.Scope, _options.RecordDomain, snapshot, snapshot.Snapshot.Coverage.IsFull, assertion.Predicate, PredicateCanonicalizer.DigestOf(assertion.Definition), result.Clauses, result.Outcome, ImmutableArray<string>.Empty));
            }
        }

        private void ProcessOpenRecording(OpenRecordingMessage message)
        {
            if (_tornDown)
            {
                message.Observer?.OnOpenRefused(message.Operation, "TornDown");
                return;
            }

            if (_recordingCoordinator == null)
            {
                message.Observer?.OnOpenRefused(message.Operation, "NoRecordingCoordinator");
                return;
            }

            if (_options.DeterministicStateCodec == null)
            {
                message.Observer?.OnOpenRefused(message.Operation, "CodecUnavailable");
                return;
            }

            if (_recordingPhase != RecordingPhase.NotRecording)
            {
                message.Observer?.OnOpenRefused(message.Operation, "AlreadyRecording");
                return;
            }

            _recordingOperation = message.Operation;
            _recordingObserver = message.Observer;
            _recordingRequest = message.Request;
            _recordingPhase = RecordingPhase.OpeningDraining;
        }

        private void ProcessCloseRecording(CloseRecordingMessage message)
        {
            if (_recordingPhase != RecordingPhase.Active || !message.Operation.Equals(_recordingOperation))
            {
                message.Observer?.OnFailed(message.Operation, "NotRecording");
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

        private void AccumulateExternalBarrier(string sourceHint, OperationId? contaminated)
        {
            if (_recordingPhase != RecordingPhase.Active)
            {
                return;
            }

            PendingBarrier barrier;
            if (_recordingEvidenceQueue.Count > 0 && _recordingEvidenceQueue[_recordingEvidenceQueue.Count - 1] is PendingBarrier tail)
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
                    return _recordingCoordinator!.CommitAssertionEvidence((AssertionEvidence)evidence);
            }
        }

        private EvidenceReadiness OfferRecordingEvidence(object evidence)
        {
            if (_recordingEvidenceQueue.Count > 0)
            {
                _recordingEvidenceQueue.Add(evidence);
                return EvidenceReadiness.Pending;
            }

            var answer = CommitRecordingEvidence(evidence);
            if (answer == EvidenceReadiness.Pending)
            {
                _recordingEvidenceQueue.Add(evidence);
            }
            else if (answer == EvidenceReadiness.Fault)
            {
                HandleRecordingEvidenceFault(evidence);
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
                var answer = _recordingCoordinator!.CommitExternalMutation(new BarrierEvidence(barrier.Revision, barrier.Hint, ImmutableArray.CreateRange(barrier.Contaminated)));
                if (answer.RequestedClose.HasValue)
                {
                    if (_recordingPhase == RecordingPhase.Active)
                    {
                        BeginRecordingClose(RecordingCloseReason.Incomplete(answer.RequestedClose.Value));
                    }
                    else if (_recordingPhase == RecordingPhase.ClosingDraining && _pendingCloseReason.IsCompleted)
                    {
                        _pendingCloseReason = RecordingCloseReason.Incomplete(answer.RequestedClose.Value);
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
            if (evidence is AssertionEvidence)
            {
                DegradeRecording(OutcomeReason.SinkFault);
                return;
            }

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
                if (_recordingEvidenceQueue[i] is WaitResolvedEvidence resolved && resolved.Operation.Equals(armed.Operation))
                {
                    _recordingEvidenceQueue.RemoveAt(i);
                }
            }
        }

        private void DegradeRecording(OutcomeReason reason)
        {
            if (_recordingPhase == RecordingPhase.Active)
            {
                BeginRecordingClose(RecordingCloseReason.Incomplete(reason));
            }
            else if (_recordingPhase == RecordingPhase.ClosingDraining && _pendingCloseReason.IsCompleted)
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
                    DrainRecordingEvidence();

                    var degraded = _recordingCoordinator!.CloseRequested;
                    if (degraded.HasValue && _pendingCloseReason.IsCompleted)
                    {
                        _pendingCloseReason = RecordingCloseReason.Incomplete(degraded.Value);
                    }

                    if (!RecordingFenceQuiescent())
                    {
                        return false;
                    }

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

        private bool RecordingFenceQuiescent() => _active == null && _admitted.Count == 0 && _committingEvidence.Count == 0 && _stalledAdmissions.Count == 0 && _recordingEvidenceQueue.Count == 0;

        private bool TryBuildOpenEvidence()
        {
            if (_pendingOpenEvidence != null)
            {
                return true;
            }

            var request = _recordingRequest!;
            RecordedObservation? baseSnapshot;
            try
            {
                if (!Recording.TryCaptureView(request.RecordViewId, request.RecordViewVersion, request.Scope, null, out baseSnapshot, out _))
                {
                    FailRecordingOpen("OpenFailed");
                    return false;
                }
            }
            catch (KernelFaultException)
            {
                FailRecordingOpen("UnknownRecordView");
                return false;
            }

            if (Recording.TryLease(baseSnapshot!, _recordingOperation) != LeaseAnswer.Retained)
            {
                FailRecordingOpen("OpenFailed");
                return false;
            }

            _pendingOpenEvidence = new OpenEvidence(_recordingOperation, request.ProfileId, request.ProfileVersion, request.RecordViewId, request.RecordViewVersion, request.Scope, request.RedactionPolicyId, Recording.SnapshotCatalog(request.RecordedPredicates), baseSnapshot!, InstanceId);
            return true;
        }

        private bool TryCommitOpenEvidence()
        {
            switch (_recordingCoordinator!.PrepareOpenEvidence(_pendingOpenEvidence!))
            {
                case EvidenceReadiness.Ready:
                    _recordingPhase = RecordingPhase.Active;
                    _pendingOpenEvidence = null;
                    _recordingObserver?.OnOpened(_recordingOperation);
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
            Recording.ReleaseRecording(_recordingOperation);
            var observer = _recordingObserver;
            var operation = _recordingOperation;
            ResetRecordingState();
            observer?.OnOpenRefused(operation, reasonCode);
            Emit(_recordingLifecycleKind, EventCausation.None, detailCode: reasonCode);
        }

        private bool TryBuildCloseEvidence()
        {
            if (_pendingCloseEvidence != null)
            {
                return true;
            }

            RecordedObservation? finalSnapshot;
            try
            {
                if (!Recording.TryCaptureView(_recordingRequest!.RecordViewId, _recordingRequest.RecordViewVersion, _recordingRequest.Scope, null, out finalSnapshot, out _))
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

            if (Recording.TryLease(finalSnapshot!, _recordingOperation) != LeaseAnswer.Retained)
            {
                FailRecordingClose("CloseFailed");
                return false;
            }

            _pendingCloseEvidence = new CloseEvidence(_recordingOperation, _pendingCloseReason, finalSnapshot!);
            return true;
        }

        private bool TryCommitCloseEvidence()
        {
            switch (_recordingCoordinator!.CommitCloseEvidence(_pendingCloseEvidence!))
            {
                case EvidenceReadiness.Ready:
                {
                    var observer = _recordingObserver;
                    var operation = _recordingOperation;
                    var reason = _pendingCloseEvidence!.Reason;
                    Recording.ReleaseRecording(operation);
                    ResetRecordingState();
                    observer?.OnClosed(operation, reason);
                    Emit(_recordingLifecycleKind, EventCausation.None, detailCode: "Closed");
                    return true;
                }

                case EvidenceReadiness.Fault:
                    FailRecordingClose("SinkFault");
                    return true;
                default:
                    return false;
            }
        }

        private void FailRecordingClose(string reasonCode)
        {
            Recording.ReleaseRecording(_recordingOperation);
            var observer = _recordingObserver;
            var operation = _recordingOperation;
            ResetRecordingState();
            observer?.OnFailed(operation, reasonCode);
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
                observer.OnFailed(recording, "InstanceIdChanged");
            }

            _tornDown = true;
            _active = null;
            _admitted.Clear();
            _committingEvidence.Clear();
            _stalledAdmissions.Clear();
            _executor?.Detach();

            foreach (var stranded in _recoveryIndex.DrainPending())
            {
                Emit(EventKind.InstanceLifecycle, EventCausation.None, operation: stranded, detailCode: "Stranded");
            }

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
            Emit(EventKind.InstanceLifecycle, EventCausation.None, detailCode: "TornDown");
        }

        private void AdoptPublication(SourcePublicationMessage message)
        {
            var publication = message.Publication;
            if (!_sourceTable.TryAdoptPublication(publication.Source, publication.Document, message.ApproximateBytes, _nodeStore))
            {
                Emit(new EventKind("PublicationRejected"), publication.Causation, detailCode: "ContractViolationOrUnknownSource");
                return;
            }

            NoteRevisionCause(null);
            Emit(EventKind.SourcePublicationAdopted, publication.Causation, revision: _nodeStore.Revision);

            var intersecting = _active != null && _active.EffectStarted && !(publication.Causation.Kind == EventCausationKind.Operation && publication.Causation.Operation.Equals(_active.Request));
            if (intersecting)
            {
                _active!.Contaminated = true;
                Emit(EventKind.ContaminationObserved, publication.Causation, operation: _active.Request, revision: _nodeStore.Revision);
            }

            if (publication.Causation.Kind != EventCausationKind.Operation)
            {
                AccumulateExternalBarrier(publication.Causation.Kind == EventCausationKind.External ? publication.Causation.ExternalHint : publication.Source, intersecting ? _active!.Request : (OperationId?)null);
            }
        }

        private ObservationSnapshotLookup PinReader(string domain)
        {
            // カーネルの生の記述子は1回だけ作り、すべての評価の読み取りで使い回す。パラメーターはオプションだけにする
            var record = string.Equals(domain, _options.RecordDomain, StringComparison.Ordinal);
            var descriptor = record ? _kernelRawRecordView ??= BuildKernelRawView(ViewFamily.Record) : _kernelRawAgentView ??= BuildKernelRawView(ViewFamily.Agent);
            var result = ObservationProjector.Project(_nodeStore, _sourceTable, descriptor, domain, _currentLogicalNow, new ObservationBudget(_options.Limits.MaxMaterializationBytes, _options.Limits.MaxMaterializationNodes), _options.Limits.MaxObservationFieldBytes, _options.Limits.MaxCoverageEntries, _projectionScratch);
            return new ObservationSnapshotLookup(result.Snapshot);
        }

        private ViewContractDescriptor BuildKernelRawView(ViewFamily family) => new ViewContractDescriptor(_kernelView.Id, family, ViewContractDescriptor.RootScope, _options.Limits.MaxMaterializationNodes, _options.Limits.MaxObservationFieldBytes, includeKeylessNodes: false, _kernelView.Version);

        private void PublishStatus()
        {
            var entries = new List<KeyValuePair<OperationId, StatusBoard.Entry>>();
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

        private IEnumerable<KeyValuePair<OperationId, StatusBoard.Entry>> PendingEntries()
        {
            foreach (var pair in _recoveryIndex.Pendings)
            {
                yield return new KeyValuePair<OperationId, StatusBoard.Entry>(pair.Key, new StatusBoard.Entry(pair.Value.Principal, QueryAnswer.Pending));
            }
        }

        private IEnumerable<KeyValuePair<OperationId, StatusBoard.Entry>> TerminalEntries()
        {
            foreach (var pair in _recoveryIndex.Terminals)
            {
                yield return new KeyValuePair<OperationId, StatusBoard.Entry>(pair.Key, new StatusBoard.Entry(pair.Value.Principal, pair.Value.Outcome == InteractionOutcome.Rejected && pair.Value.RejectionReason.HasValue ? QueryAnswer.Rejected(pair.Value.RejectionReason.Value) : QueryAnswer.Terminal(pair.Value.Outcome)));
            }
        }

        private void Emit(EventKind kind, EventCausation causation, OperationId? operation = null, long? logicalOrder = null, long? revision = null, string? detailCode = null)
        {
            // フィールド単位で発行し、トレースイベントごとにSemanticEventを確保しない。リングはスナップショットされたときにだけ公開用のイベントを実体化するため
            _trace.Emit(kind, InstanceId, causation, operation, logicalOrder, revision, detailCode);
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
            internal Interaction(OperationId request, long order, Digest fingerprint, CapabilityInvocation invocation, InvocationPayload payload, InvocationContext envelope, string domain, NodeId target, CapabilityDescriptor descriptor)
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

            internal OperationId Request { get; }

            internal long Order { get; }

            internal Digest Fingerprint { get; }

            internal CapabilityInvocation Invocation { get; }

            internal InvocationPayload? Payload { get; set; }

            internal InvocationContext Envelope { get; }

            internal string Domain { get; }

            internal NodeId Target { get; }

            internal CapabilityDescriptor Descriptor { get; }

            internal InteractionState State { get; set; }

            internal bool EffectPermitted { get; set; }

            internal bool EffectStarted { get; set; }

            internal bool Fenced { get; set; }

            internal SideEffectCompletion? Completion { get; set; }

            internal bool CancellationRequested { get; set; }

            internal bool CancellationDelivered { get; set; }

            internal long? CancelRequestedOrder { get; set; }

            internal bool Contaminated { get; set; }

            internal Digest[]? CommittedChildFingerprints { get; set; }

            internal TerminalEvidence? PendingTerminal { get; set; }
        }

        private sealed class PendingBarrier
        {
            internal PendingBarrier(string hint)
            {
                Hint = hint;
            }

            internal string Hint { get; }

            internal long Revision { get; set; }

            internal List<OperationId> Contaminated { get; } = new List<OperationId>();
        }

        private sealed class WaitEntry
        {
            internal WaitEntry(OperationId operation, RecordedPredicateDescriptor predicate, PredicateDefinition definition, string domain, long timeoutAtLogicalTime, IWaitObserver observer, bool recordedArm)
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

            internal RecordedPredicateDescriptor Predicate { get; }

            internal PredicateDefinition Definition { get; }

            internal string Domain { get; }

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

            internal OutcomeReason? RejectionReason { get; private set; }

            internal OutcomeReason? FaultCode { get; private set; }

            internal CancellationPhase? CancellationPhase { get; private set; }

            internal string? CancellationDisposition { get; private set; }

            internal PostconditionResult? Postcondition { get; private set; }

            internal static TerminalDetails Succeeded(PostconditionResult? postcondition) => new TerminalDetails(InteractionOutcome.Succeeded) { Postcondition = postcondition };

            internal static TerminalDetails Rejected(OutcomeReason reason) => new TerminalDetails(InteractionOutcome.Rejected) { RejectionReason = reason };

            internal static TerminalDetails Faulted(OutcomeReason code, bool effectPermitted, bool effectStarted, PostconditionResult? postcondition = null) => new TerminalDetails(InteractionOutcome.Faulted) { FaultCode = code, Postcondition = postcondition };

            internal static TerminalDetails Cancelled(CancellationPhase phase, string? disposition = null) => new TerminalDetails(InteractionOutcome.Cancelled) { CancellationPhase = phase, CancellationDisposition = disposition };
        }

        private sealed class RegistryFacade : IRegistry
        {
            private readonly SignalRouterKernel _kernel;

            internal RegistryFacade(SignalRouterKernel kernel)
            {
                _kernel = kernel;
            }

            public void RegisterCapability(CapabilityDescriptor descriptor)
            {
                RequireBeforeStart();
                if (descriptor == null)
                {
                    throw new ArgumentNullException(nameof(descriptor));
                }

                if (_kernel._capabilities.ContainsKey(descriptor.Capability))
                {
                    throw new ArgumentException("Duplicate capability.", nameof(descriptor));
                }

                _kernel._capabilities.Add(descriptor.Capability, descriptor);
            }

            public NodeId RegisterNode(NodeDescriptor descriptor)
            {
                if (descriptor == null)
                {
                    throw new ArgumentNullException(nameof(descriptor));
                }

                var registration = descriptor.ToRegistration();
                if (!_kernel._started)
                {
                    return _kernel._nodeStore.Register(registration);
                }

                _kernel._mailbox.EnqueueControl(new RegistrationMessage(RegistrationMessage.Operation.Register, registration, default, null, default, false, null));
                return descriptor.Id;
            }

            public NodeId RegisterNode(NodeRegistration registration)
            {
                RequireBeforeStart();
                return _kernel._nodeStore.Register(registration);
            }

            public void RegisterNode(NodeRegistration registration, IRegistrationObserver? observer)
            {
                if (registration == null)
                {
                    throw new ArgumentNullException(nameof(registration));
                }

                _kernel._mailbox.EnqueueControl(new RegistrationMessage(RegistrationMessage.Operation.Register, registration, default, null, default, false, observer));
            }

            public void UnregisterNode(NodeId node, IRegistrationObserver? observer = null)
            {
                _kernel._mailbox.EnqueueControl(new RegistrationMessage(RegistrationMessage.Operation.Unregister, null, node, null, default, false, observer));
            }

            public void UpdateAttributes(NodeId node, ImmutableArray<NodeAttribute> updates, IRegistrationObserver? observer = null)
            {
                if (updates.IsDefault)
                {
                    throw new ArgumentNullException(nameof(updates));
                }

                _kernel._mailbox.EnqueueControl(new RegistrationMessage(RegistrationMessage.Operation.UpdateAttributes, null, node, updates, default, false, observer));
            }

            public void SetCapabilityAvailability(NodeId node, CapabilityId capability, bool available, IRegistrationObserver? observer = null)
            {
                _kernel._mailbox.EnqueueControl(new RegistrationMessage(RegistrationMessage.Operation.SetAvailability, null, node, null, capability, available, observer));
            }

            public void RegisterStateSource(StateSourceRegistration registration)
            {
                RequireBeforeStart();
                _kernel._sourceTable.Register(registration);
            }

            public void RegisterViewContract(ViewContractDescriptor descriptor)
            {
                RequireBeforeStart();
                if (descriptor == null)
                {
                    throw new ArgumentNullException(nameof(descriptor));
                }

                if (descriptor.ViewId.StartsWith("kernel-raw", StringComparison.Ordinal))
                {
                    throw new ArgumentException("The kernel-raw identifier family is reserved.", nameof(descriptor));
                }

                if (_kernel._viewContracts.Count >= _kernel._options.Limits.MaxRegisteredViewContracts)
                {
                    throw new ArgumentException("Registered view contracts are at capacity.", nameof(descriptor));
                }

                var key = (descriptor.ViewId, descriptor.Version);
                if (_kernel._viewContracts.ContainsKey(key))
                {
                    throw new ArgumentException("Duplicate view contract.", nameof(descriptor));
                }

                _kernel._viewContracts.Add(key, descriptor);
            }

            public IReadOnlyList<ObservedNode> GetNodes()
            {
                var list = new List<ObservedNode>();
                foreach (var record in _kernel._nodeStore.LiveRecords)
                {
                    list.Add(ToObservedNode(record));
                }

                list.Sort(static (left, right) => string.CompareOrdinal(left.Key, right.Key));
                return list;
            }

            public bool TryGetNode(NodeId nodeId, out ObservedNode? node)
            {
                if (_kernel._nodeStore.TryResolveLive(nodeId, out var record))
                {
                    node = ToObservedNode(record);
                    return true;
                }

                if (!nodeId.IsDefault && _kernel._nodeStore.TryResolveByKey(nodeId.Value, out record))
                {
                    node = ToObservedNode(record);
                    return true;
                }

                node = null;
                return false;
            }

            public IReadOnlyCollection<CapabilityDescriptor> Capabilities => _kernel._capabilities.Values;

            public IReadOnlyList<StateSourceRegistration> StateSources
            {
                get
                {
                    var list = new List<StateSourceRegistration>(_kernel._sourceTable.Registrations);
                    list.Sort(static (left, right) => string.CompareOrdinal(left.Key, right.Key));
                    return list;
                }
            }

            private static ObservedNode ToObservedNode(NodeRecord record)
            {
                var attrs = ImmutableArray.CreateBuilder<ObservedAttribute>(record.Attributes.Count);
                foreach (var attribute in record.Attributes.Values)
                {
                    attrs.Add(attribute.Sensitivity == Sensitivity.Sensitive ? new ObservedAttribute(attribute.Name, default, redacted: true) : new ObservedAttribute(attribute.Name, attribute.Value, redacted: false));
                }

                var caps = ImmutableArray.CreateBuilder<ObservedCapability>(record.Availability.Count);
                foreach (var pair in record.Availability)
                {
                    caps.Add(new ObservedCapability(pair.Key, pair.Value));
                }

                return new ObservedNode(record.Registration.AuthorKey ?? record.Id.Value, record.Registration.Role, record.Registration.Parent, attrs.MoveToImmutable(), caps.MoveToImmutable(), visibleChildCount: 0);
            }

            private void RequireBeforeStart()
            {
                if (_kernel._started)
                {
                    throw new KernelFaultException("Static registration is only valid before Start.");
                }
            }
        }

        private sealed class CompletionSink : ISideEffectCompletionSink
        {
            private readonly SignalRouterKernel _kernel;

            internal CompletionSink(SignalRouterKernel kernel)
            {
                _kernel = kernel;
            }

            public void ReportFenceReached(OperationId operationId)
            {
                _kernel._mailbox.EnqueuePostFence(new FenceMessage(operationId));
            }

            public void ReportCompletion(SideEffectCompletion completion)
            {
                if (completion == null)
                {
                    throw new ArgumentNullException(nameof(completion));
                }

                _kernel._mailbox.EnqueuePostFence(new CompletionMessage(completion));
            }
        }

        private sealed class DiagnosticsFacade : IDiagnostics
        {
            internal DiagnosticsFacade(KernelTraceRing trace, TimelineIndex timeline)
            {
                Trace = trace;
                Timeline = timeline;
            }

            public KernelTraceRing Trace { get; }

            public TimelineIndex Timeline { get; }
        }

        private sealed class RecordingFacade : IRecordingController
        {
            private readonly SignalRouterKernel _kernel;

            internal RecordingFacade(SignalRouterKernel kernel)
            {
                _kernel = kernel;
            }

            public bool IsRecording => _kernel._recordingPhase == RecordingPhase.Active;

            public bool CanAddress => _kernel._options.DeterministicStateCodec != null && !_kernel._tornDown;

            public bool RecordViewIsRevisionPure => !_kernel._sampledVisibleToRecord;

            public OperationId Start(RecordingOpenRequest request, IRecordingObserver? observer = null)
            {
                if (request == null)
                {
                    throw new ArgumentNullException(nameof(request));
                }

                var operation = new OperationId("recording-" + Interlocked.Increment(ref _kernel._recordingCounter).ToString(CultureInfo.InvariantCulture));
                _kernel._mailbox.EnqueueControl(new OpenRecordingMessage(operation, request, observer));
                return operation;
            }

            public OperationId Start(string? scope = null, IRecordingObserver? observer = null)
            {
                var request = new RecordingOpenRequest(RecordingOpenRequest.DefaultProfileId, RecordingOpenRequest.DefaultRecordViewId, scope ?? ViewContractDescriptor.RootScope);
                return Start(request, observer);
            }

            public void Stop(OperationId recording, IRecordingObserver? observer = null)
            {
                if (recording.IsDefault)
                {
                    throw new ArgumentException("A non-default recording operation is required.", nameof(recording));
                }

                _kernel._mailbox.EnqueueControl(new CloseRecordingMessage(recording, observer));
            }

            public void Stop(IRecordingObserver? observer = null)
            {
                if (_kernel._recordingOperation.IsDefault)
                {
                    observer?.OnFailed(default, "NotRecording");
                    return;
                }

                Stop(_kernel._recordingOperation, observer);
            }

            public RecordedObservation? CaptureObservation(string viewId, string scope = ViewContractDescriptor.RootScope, long? expectedRevision = null, string viewVersion = ContractGrammar.DefaultVersion)
            {
                return TryCaptureView(viewId, viewVersion, scope, expectedRevision, out var observation, out _) ? observation : null;
            }

            public bool TryCaptureView(string viewId, string viewVersion, string scope, long? expectedBasis, out RecordedObservation? observation, out bool basisMismatch)
            {
                if (_kernel._options.DeterministicStateCodec == null)
                {
                    throw new KernelFaultException("Record observation requires the deterministic state codec.");
                }

                if (!_kernel._viewContracts.TryGetValue((viewId, viewVersion), out var descriptor) || descriptor.Family != ViewFamily.Record)
                {
                    throw new KernelFaultException("Record observation requires a registered Record-family view.");
                }

                ContractGrammar.ValidateIdentifier(scope, nameof(scope));
                if (!_kernel.IsRequestableScope(scope, descriptor, _kernel._options.RecordDomain))
                {
                    throw new KernelFaultException("The requested scope is outside the registered view contract's scope.");
                }

                if (expectedBasis.HasValue && expectedBasis.Value != _kernel._nodeStore.Revision)
                {
                    observation = null;
                    basisMismatch = true;
                    return false;
                }

                var effective = string.Equals(scope, descriptor.Scope, StringComparison.Ordinal) ? descriptor : new ViewContractDescriptor(descriptor.ViewId, descriptor.Family, scope, descriptor.MaxNodes, descriptor.MaxFieldBytes, descriptor.IncludeKeylessNodes, descriptor.Version);
                observation = _kernel.MaterializeRecord(effective, _kernel.MaterializationCeiling(), out _);
                basisMismatch = false;
                return true;
            }

            public LeaseAnswer TryLease(RecordedObservation observation, OperationId recording)
            {
                if (observation == null)
                {
                    throw new ArgumentNullException(nameof(observation));
                }

                if (recording.IsDefault)
                {
                    throw new ArgumentException("A lease requires a non-default recording operation.", nameof(recording));
                }

                if (_kernel._options.DeterministicStateCodec == null)
                {
                    return LeaseAnswer.Unaddressable;
                }

                while (true)
                {
                    var answer = _kernel._stateStore.TryPut(_kernel._options.RecordDomain, observation.Canonical.ContentDigest, observation.Snapshot, observation.Canonical.Length);
                    switch (answer)
                    {
                        case PutAnswer.Retained:
                            _kernel._stateStore.TryPin(_kernel._options.RecordDomain, observation.Canonical.ContentDigest, LeaseOwner.Of(recording));
                            return LeaseAnswer.Retained;
                        case PutAnswer.OverBlobBound:
                            return LeaseAnswer.OverBlobBound;
                        default:
                            if (!_kernel._timeline.TryEvictOldest())
                            {
                                return LeaseAnswer.OverBudget;
                            }

                            break;
                    }
                }
            }

            public bool TryGetAfterObservation(OperationId operationId, out RecordedObservation? observation)
            {
                if (operationId.IsDefault)
                {
                    throw new ArgumentException("A non-default operation is required.", nameof(operationId));
                }

                if (_kernel._afterBases.TryGetValue(operationId, out var retained))
                {
                    observation = retained;
                    return true;
                }

                observation = null;
                return false;
            }

            public void ReleaseRecording(OperationId recording)
            {
                if (recording.IsDefault)
                {
                    throw new ArgumentException("A non-default recording operation is required.", nameof(recording));
                }

                _kernel._stateStore.ReleaseOwner(LeaseOwner.Of(recording));
            }

            public RecordingCatalog SnapshotCatalog(ImmutableArray<RecordedPredicateDescriptor> recordedPredicates)
            {
                var completions = new CompletionBinding[_kernel._capabilities.Count];
                var index = 0;
                foreach (var pair in _kernel._capabilities)
                {
                    completions[index++] = new CompletionBinding(pair.Key, pair.Value.CompletionProfile);
                }

                Array.Sort(completions, static (left, right) => left.Capability.CompareTo(right.Capability));

                var predicates = new RecordedPredicateDescriptor[recordedPredicates.Length];
                for (var predicateIndex = 0; predicateIndex < recordedPredicates.Length; predicateIndex++)
                {
                    predicates[predicateIndex] = recordedPredicates[predicateIndex];
                }

                Array.Sort(predicates, static (left, right) =>
                {
                    var byId = string.CompareOrdinal(left.Id, right.Id);
                    return byId != 0 ? byId : ContractGrammar.CompareVersions(left.Version, right.Version);
                });

                return new RecordingCatalog(ImmutableArray.CreateRange(completions), _kernel._sourceTable.SnapshotBindings(), ImmutableArray.CreateRange(predicates), BootstrapStateSourceTableVersion);
            }

            public void ReleaseLease(Digest contentDigest, OperationId recording)
            {
                if (contentDigest.IsDefault)
                {
                    throw new ArgumentException("A non-default digest is required.", nameof(contentDigest));
                }

                if (recording.IsDefault)
                {
                    throw new ArgumentException("A non-default recording operation is required.", nameof(recording));
                }

                _kernel._stateStore.Release(_kernel._options.RecordDomain, contentDigest, LeaseOwner.Of(recording));
            }
        }
    }
}
