using System;
using System.Collections.Generic;
using NUnit.Framework;
using SignalRouter.AdapterSdk;
using SignalRouter.Codec.CanonicalState;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;
using SignalRouter.Kernel;
using SignalRouter.Recording;

namespace SignalRouter.Replay.Tests;

internal sealed class ReplayArtifactWorld
{
    internal static readonly SecurityDomainId _agentDomain = new("agent-domain");
    internal static readonly SecurityDomainId _recordDomain = new("record-domain");
    internal static readonly Principal _agent = new(
        Principal.WellKnownKinds.AgentSession,
        "agent-1"
    );
    internal static readonly CapabilityContractRef _invoke = new(
        new CapabilityContractId("Invoke"),
        new ContractVersion(1, 0)
    );
    internal static readonly CompletionProfileRef _applied = new(
        new CompletionProfileId("Applied"),
        new ContractVersion(1, 0)
    );
    internal static readonly ViewContractRef _recordView = new(
        new ViewContractId("record-standard"),
        new ContractVersion(1, 0)
    );
    internal static readonly PredicateContractRef _countIsFive = new(
        new PredicateContractId("countIsFive"),
        new ContractVersion(1, 0)
    );

    internal static readonly ArtifactReadLimits _limits = new(
        maxArtifactBytes: 8L * 1024 * 1024,
        maxRecordCount: 4096,
        maxRecordBytes: 1024 * 1024,
        maxBlobBytes: 1024 * 1024,
        maxStringLength: 64 * 1024
    );

    internal static PredicateDefinition CountIsFiveDefinition() =>
        new(
            ValueArray<PredicateClause>.From(
                new[]
                {
                    new PredicateClause(
                        new ClauseId("c0"),
                        new ComparisonExpression(
                            new FieldPath("sources/inventory/count"),
                            ComparisonOperator.Eq,
                            PredicateOperand.Of(5L)
                        )
                    ),
                }
            )
        );

    internal static ReplayComparisonProfile Profile(ContractVersion? version = null) =>
        new(
            new ReplayComparisonProfileRef(
                new ReplayComparisonProfileId("strict"),
                version ?? new ContractVersion(1, 0)
            ),
            _recordView,
            "root",
            new RedactionPolicyId("default-redaction"),
            ReplayComparisonProfile.MatchByAuthorKey,
            ValueArray<ComparedNodeRule>.Empty,
            ValueArray<ComparedSourceRule>.Empty,
            ValueArray<ItemKeyRule>.Empty,
            ValueArray<CollectionRule>.Empty,
            ValueArray<NormalizationRule>.Empty,
            // この世界は、文書のない、リビジョンに結びついたソースで起動します。なので base の
            // スナップショットには、設計として SourceUnavailable の完全性エントリが入ります。両側が
            // それを共有していて、重なった unknown の領域は歩行（walk）から隠れます
            // （recording-replay.md §5.2）。
            requireCompleteForScope: false,
            ValueArray<ExtensionPolicy>.Empty,
            ValueArray<ContractVersion>.Empty
        );

    private sealed class Executor : IEffectExecutor
    {
        private IEffectCompletionSink? _sink;

        internal List<EffectRequest> Requests { get; } = new();

        public void Attach(IEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public EffectAdoption Execute(EffectRequest request)
        {
            Requests.Add(request);
            return EffectAdoption.Adopted;
        }

        public void RequestCancel(EffectPermitToken permit) { }

        internal void CompleteLast()
        {
            _sink!.ReportCompletion(
                new EffectCompletion(
                    Requests[^1].Permit,
                    EffectResolution.Succeeded(
                        new CompletionEvidence(_applied, CompletionEvidenceKind.Applied, default)
                    ),
                    continuations: null
                )
            );
        }

        internal void CompleteCancelledLast()
        {
            _sink!.ReportCompletion(
                new EffectCompletion(
                    Requests[^1].Permit,
                    EffectResolution.Cancelled(CancellationPhase.DuringEffect, "PartialEffect"),
                    continuations: null
                )
            );
        }
    }

    internal sealed class AutoCompletingExecutor : IEffectExecutor
    {
        private IEffectCompletionSink? _sink;

        internal KernelRuntime? Runtime { get; set; }

        internal long? PublishCountOnEffect { get; set; }

        public void Attach(IEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public EffectAdoption Execute(EffectRequest request)
        {
            if (PublishCountOnEffect.HasValue)
            {
                var answer = Runtime!.Ingress.PublishSourceDocument(
                    new SourcePublication(
                        new StateSourceKey("inventory"),
                        new SourceDocument(
                            ValueArray<NamedField>.From(
                                new[]
                                {
                                    new NamedField(
                                        "count",
                                        FieldValue.Of(PublishCountOnEffect.Value)
                                    ),
                                }
                            )
                        ),
                        EventCausation.OfRequest(request.Permit.Request)
                    )
                );
                Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
            }

            _sink!.ReportCompletion(
                new EffectCompletion(
                    request.Permit,
                    EffectResolution.Succeeded(
                        new CompletionEvidence(_applied, CompletionEvidenceKind.Applied, default)
                    ),
                    continuations: null
                )
            );
            return EffectAdoption.Adopted;
        }

        public void RequestCancel(EffectPermitToken permit) { }
    }

    private sealed class LifecycleObserver : IRecordingObserver
    {
        internal List<string> Answers { get; } = new();

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) =>
            Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason) =>
            Answers.Add("Closed");

        public void OnFailed(OperationId recording, string reasonCode) =>
            Answers.Add("Failed:" + reasonCode);
    }

    private sealed class WaitObserver : IWaitObserver
    {
        public void OnResolved(OperationId operation, PredicateResolution resolution) { }
    }

    private sealed class AssertionObserver : IAssertionObserver
    {
        public void OnEvaluated(ValueArray<PredicateEvaluationResult> results) { }
    }

    private sealed class ManualClock : IMonotonicClock
    {
        public long Now => 0;
    }

    private readonly Executor _executor = new();
    private readonly LifecycleObserver _observer = new();
    private OperationId _recording;
    private long _logicalNow = 100;

    internal KernelRuntime Runtime { get; }

    internal MemoryArtifactStore Store { get; } = new();

    internal ReplayArtifactWorld(
        bool sensitiveArgument = false,
        ExternalMutationPolicy externalMutationPolicy = ExternalMutationPolicy.BarrierContinue,
        long? autoPublishCount = null
    )
    {
        var coordinator = new DurableEvidenceCoordinator(
            Store,
            new RecordingCoordinatorOptions(
                Profile(),
                allowNonDurableStore: true,
                externalMutationPolicy: externalMutationPolicy
            )
        );
        Runtime = BuildRuntime(coordinator, sensitiveArgument, "incarnation-1");
        if (autoPublishCount.HasValue)
        {
            var auto = new AutoCompletingExecutor
            {
                Runtime = Runtime,
                PublishCountOnEffect = autoPublishCount,
            };
            Runtime.Start(auto);
        }
        else
        {
            Runtime.Start(_executor);
        }
    }

    internal static KernelRuntime BuildRuntime(
        IEvidenceCoordinator? coordinator,
        bool sensitiveArgument,
        string incarnation
    )
    {
        var options = new KernelOptions(
            new ManualClock(),
            new byte[] { 9, 9, 9, 9 },
            ValueArray<PrincipalDomainBinding>.From(
                new[]
                {
                    new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, _agentDomain),
                }
            ),
            _recordDomain,
            canonicalStateCodec: new CanonicalStateCodec()
        );
        var runtime = new KernelRuntime(
            new RuntimeIncarnationId(incarnation),
            options,
            coordinator
        );
        runtime.Bootstrap.RegisterCapabilityContract(
            new CapabilityContractDescriptor(
                _invoke,
                sensitiveArgument
                    ? new ArgumentSchema(
                        ValueArray<ArgumentField>.From(
                            new[]
                            {
                                new ArgumentField(
                                    "token",
                                    FieldType.String,
                                    required: true,
                                    Sensitivity.Sensitive
                                ),
                            }
                        )
                    )
                    : ArgumentSchema.Empty,
                precondition: null,
                _applied,
                postcondition: null
            )
        );
        runtime.Bootstrap.RegisterViewContract(
            new ViewContractDescriptor(
                _recordView,
                ViewFamily.Record,
                "root",
                maxNodes: 256,
                maxFieldBytes: 4096,
                includeKeylessNodes: false
            )
        );
        runtime.Bootstrap.RegisterNode(
            new NodeRegistration(
                new AuthorKey("save"),
                NodeRole.Button,
                parent: null,
                ValueArray<NodeAttribute>.From(
                    new[]
                    {
                        new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard),
                    }
                ),
                ValueArray<CapabilityDeclaration>.From(
                    new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }
                ),
                new ExposurePolicy(
                    ValueArray<SecurityDomainId>.From(new[] { _agentDomain, _recordDomain })
                )
            )
        );
        runtime.Bootstrap.RegisterStateSource(
            new StateSourceRegistration(
                new StateSourceKey("inventory"),
                new StateSourceContractDescriptor(
                    new StateSourceContractRef(
                        new StateSourceContractId("inventory"),
                        new ContractVersion(1, 0)
                    ),
                    ValueArray<SourceFieldSchema>.From(
                        new[]
                        {
                            new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard),
                        }
                    ),
                    agentVisible: true,
                    recordVisible: true,
                    maxDocumentBytes: 4096
                ),
                StateSourceClass.RevisionBound
            )
        );
        runtime.Bootstrap.RegisterPredicateContract(_countIsFive, CountIsFiveDefinition());
        return runtime;
    }

    internal void Open()
    {
        _recording = Runtime.Recording.OpenRecording(
            new RecordingOpenRequest(
                Profile().Reference,
                _recordView,
                "root",
                new RedactionPolicyId("default-redaction")
            ),
            _observer
        );
        PumpUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Opened"));
    }

    internal void Close()
    {
        Runtime.Recording.CloseRecording(_recording, _observer);
        PumpUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Closed"));
    }

    internal void SubmitAuto(string request, InvocationPayload? payload = null)
    {
        // 自動で完了する実行役は、ポンプの中で発行して完了します。
        Runtime.Ingress.Submit(
            new IntentSubmission(
                new RequestId(request),
                _invoke,
                TargetReference.ForKey(new AuthorKey("save")),
                payload ?? InvocationPayload.Empty,
                new IdentityEnvelope(
                    _agent,
                    IngressPath.InProcessApi,
                    Provenance.Automation,
                    Causality.Root()
                ),
                observer: null
            )
        );
        PumpUntilIdle();
    }

    internal void ArmWait()
    {
        Runtime.Control.ArmWait(_countIsFive, _agent, long.MaxValue, new WaitObserver());
        PumpUntilIdle();
    }

    internal void SubmitAndComplete(string request, InvocationPayload? payload = null)
    {
        Runtime.Ingress.Submit(
            new IntentSubmission(
                new RequestId(request),
                _invoke,
                TargetReference.ForKey(new AuthorKey("save")),
                payload ?? InvocationPayload.Empty,
                new IdentityEnvelope(
                    _agent,
                    IngressPath.InProcessApi,
                    Provenance.Automation,
                    Causality.Root()
                ),
                observer: null
            )
        );
        PumpUntilIdle();
        _executor.CompleteLast();
        PumpUntilIdle();
    }

    internal void SubmitWithoutCompleting(string request)
    {
        Runtime.Ingress.Submit(
            new IntentSubmission(
                new RequestId(request),
                _invoke,
                TargetReference.ForKey(new AuthorKey("save")),
                InvocationPayload.Empty,
                new IdentityEnvelope(
                    _agent,
                    IngressPath.InProcessApi,
                    Provenance.Automation,
                    Causality.Root()
                ),
                observer: null
            )
        );
        PumpUntilIdle();
    }

    internal void CompletePending()
    {
        _executor.CompleteLast();
        PumpUntilIdle();
    }

    internal void CompleteCancelled()
    {
        // アダプターはエフェクトの途中のキャンセルを尊重します。エフェクトは、始まったあとで
        // Cancelled(DuringEffect) として終わります。
        PumpUntilIdle();
        _executor.CompleteCancelledLast();
        PumpUntilIdle();
    }

    internal void ReportExternal(string hint)
    {
        Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport(hint, null, null));
        PumpUntilIdle();
    }

    internal void SubmitAndCancelBeforeEffect(string request)
    {
        // ちょうど1ターンで受け付けて、インタラクションがまだ受け付け済みのキューで待っている
        // あいだにキャンセルします。許可が一度も発行されていない、BeforeEffect のキャンセルです。
        //
        Runtime.Ingress.Submit(
            new IntentSubmission(
                new RequestId(request),
                _invoke,
                TargetReference.ForKey(new AuthorKey("save")),
                InvocationPayload.Empty,
                new IdentityEnvelope(
                    _agent,
                    IngressPath.InProcessApi,
                    Provenance.Automation,
                    Causality.Root()
                ),
                observer: null
            )
        );
        Runtime.Pump(
            new PumpBudget(1, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update)
        );
        Runtime.Control.RequestCancel(new RequestId(request));
        PumpUntilIdle();
    }

    internal void TearDown()
    {
        Runtime.Control.TearDownIncarnation();
        PumpUntilIdle();
    }

    internal void ArmWaitWithTimeout(long timeoutAtLogicalTime)
    {
        Runtime.Control.ArmWait(_countIsFive, _agent, timeoutAtLogicalTime, new WaitObserver());
        PumpUntilIdle();
    }

    internal void AdvanceLogicalTime(long to)
    {
        _logicalNow = to;
        PumpUntilIdle();
    }

    internal void EvaluateAssertion()
    {
        Runtime.Control.EvaluateAssertions(
            new AssertionBatch(
                ValueArray<PredicateContractRef>.From(new[] { _countIsFive }),
                _agent,
                new AssertionObserver()
            )
        );
        PumpUntilIdle();
    }

    internal void PublishCount(long count)
    {
        var answer = Runtime.Ingress.PublishSourceDocument(
            new SourcePublication(
                new StateSourceKey("inventory"),
                new SourceDocument(
                    ValueArray<NamedField>.From(
                        new[] { new NamedField("count", FieldValue.Of(count)) }
                    )
                ),
                EventCausation.OfRequest(new RequestId("pub-cause"))
            )
        );
        Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
        PumpUntilIdle();
    }

    internal byte[] Artifact() => Store.ReadAll(_recording.Value, _limits.MaxArtifactBytes);

    private void PumpUntilIdle(int maxPumps = 24)
    {
        for (var i = 0; i < maxPumps; i++)
        {
            var report = Runtime.Pump(
                new PumpBudget(64, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update)
            );
            if (!report.WorkRemaining)
            {
                return;
            }
        }

        throw new InvalidOperationException("The kernel did not become idle.");
    }
}
