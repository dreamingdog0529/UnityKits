using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Recording;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Replay.Tests;

internal sealed class ReplayArtifactWorld
{
    internal static readonly SecurityDomainId _agentDomain = new("agent-domain");
    internal static readonly SecurityDomainId _recordDomain = new("record-domain");
    internal static readonly Principal _agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");
    internal static readonly CapabilityRef _invoke = new(new CapabilityId("Invoke"), new ContractVersion(1, 0));
    internal static readonly CompletionProfileRef _applied = new(new CompletionProfileId("Applied"), new ContractVersion(1, 0));
    internal static readonly ViewContractRef _recordView = new(new ViewContractId("record-standard"), new ContractVersion(1, 0));
    internal static readonly RecordedPredicateRef _countIsFive = new(new RecordedPredicateId("countIsFive"), new ContractVersion(1, 0));

    internal static readonly ArtifactReadLimits _limits = new(maxArtifactBytes: 8L * 1024 * 1024, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);

    internal static PredicateDefinition CountIsFiveDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(5L))) }));

    internal static ReplayComparisonProfile Profile(ContractVersion? version = null) => new(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("strict"), version ?? new ContractVersion(1, 0)), _recordView, "root", new RedactionPolicyId("default-redaction"), ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: false, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<ContractVersion>.Empty);

    private sealed class Executor : IExternalSideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal List<SideEffectRequest> Requests { get; } = new();

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectAdoption Execute(SideEffectRequest request)
        {
            Requests.Add(request);
            return SideEffectAdoption.Adopted;
        }

        public void RequestCancel(SideEffectPermitToken permit) { }

        internal void CompleteLast()
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].Permit, SideEffectResolution.Succeeded(new CompletionEvidence(_applied, CompletionEvidenceKind.Applied, default)), continuations: null));
        }

        internal void CompleteCancelledLast()
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].Permit, SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "PartialEffect"), continuations: null));
        }
    }

    internal sealed class AutoCompletingExecutor : IExternalSideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal KernelRuntime? Runtime { get; set; }

        internal long? PublishCountOnEffect { get; set; }

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectAdoption Execute(SideEffectRequest request)
        {
            if (PublishCountOnEffect.HasValue)
            {
                var answer = Runtime!.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(PublishCountOnEffect.Value)) })), EventCausation.OfRequest(request.Permit.Request)));
                Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
            }

            _sink!.ReportCompletion(new SideEffectCompletion(request.Permit, SideEffectResolution.Succeeded(new CompletionEvidence(_applied, CompletionEvidenceKind.Applied, default)), continuations: null));
            return SideEffectAdoption.Adopted;
        }

        public void RequestCancel(SideEffectPermitToken permit) { }
    }

    private sealed class LifecycleObserver : IRecordingObserver
    {
        internal List<string> Answers { get; } = new();

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) => Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason) => Answers.Add("Closed");

        public void OnFailed(OperationId recording, string reasonCode) => Answers.Add("Failed:" + reasonCode);
    }

    private sealed class WaitObserver : IWaitObserver
    {
        public void OnResolved(OperationId operation, PredicateResolution resolution) { }
    }

    private sealed class AssertionObserver : IAssertionObserver
    {
        public void OnEvaluated(ImmutableArray<PredicateEvaluationResult> results) { }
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

    internal ReplayArtifactWorld(bool sensitiveArgument = false, ExternalMutationPolicy externalMutationPolicy = ExternalMutationPolicy.BarrierContinue, long? autoPublishCount = null)
    {
        var coordinator = new DurableEvidenceCoordinator(Store, new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, externalMutationPolicy: externalMutationPolicy));
        Runtime = BuildRuntime(coordinator, sensitiveArgument, "incarnation-1");
        if (autoPublishCount.HasValue)
        {
            var auto = new AutoCompletingExecutor { Runtime = Runtime, PublishCountOnEffect = autoPublishCount };
            Runtime.Start(auto);
        }
        else
        {
            Runtime.Start(_executor);
        }
    }

    internal static KernelRuntime BuildRuntime(IEvidenceCoordinator? coordinator, bool sensitiveArgument, string incarnation)
    {
        var options = new KernelOptions(new ManualClock(), new byte[] { 9, 9, 9, 9 }, ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, _agentDomain) }), _recordDomain, deterministicStateCodec: new DeterministicStateCodec());
        var runtime = new KernelRuntime(new RuntimeIncarnationId(incarnation), options, NullLogger<KernelRuntime>.Instance, coordinator);
        runtime.Bootstrap.RegisterCapability(new CapabilityDescriptor(_invoke, sensitiveArgument ? new ArgumentSchema(ImmutableArray.CreateRange(new[] { new ArgumentField("token", FieldType.String, required: true, Sensitivity.Sensitive) })) : ArgumentSchema.Empty, precondition: null, _applied, postcondition: null));
        runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("save"), NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { _agentDomain, _recordDomain }))));
        runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("inventory"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));
        return runtime;
    }

    internal void Open()
    {
        _recording = Runtime.Recording.OpenRecording(new RecordingOpenRequest(Profile().Reference, _recordView, "root", new RedactionPolicyId("default-redaction"), ImmutableArray.CreateRange(new[] { _countIsFive })), _observer);
        AdvanceUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Opened"));
    }

    internal void Close()
    {
        Runtime.Recording.CloseRecording(_recording, _observer);
        AdvanceUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Closed"));
    }

    internal void SubmitAuto(string request, InvocationPayload? payload = null)
    {
        Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), _invoke, TargetReference.ForKey(new AuthorKey("save")), payload ?? InvocationPayload.Empty, new IdentityEnvelope(_agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));
        AdvanceUntilIdle();
    }

    internal void ArmWait()
    {
        Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, long.MaxValue, new WaitObserver());
        AdvanceUntilIdle();
    }

    internal void SubmitAndComplete(string request, InvocationPayload? payload = null)
    {
        Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), _invoke, TargetReference.ForKey(new AuthorKey("save")), payload ?? InvocationPayload.Empty, new IdentityEnvelope(_agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));
        AdvanceUntilIdle();
        _executor.CompleteLast();
        AdvanceUntilIdle();
    }

    internal void SubmitWithoutCompleting(string request)
    {
        Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), _invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty, new IdentityEnvelope(_agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));
        AdvanceUntilIdle();
    }

    internal void CompletePending()
    {
        _executor.CompleteLast();
        AdvanceUntilIdle();
    }

    internal void CompleteCancelled()
    {
        AdvanceUntilIdle();
        _executor.CompleteCancelledLast();
        AdvanceUntilIdle();
    }

    internal void ReportExternal(string hint)
    {
        Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport(hint, null, null));
        AdvanceUntilIdle();
    }

    internal void SubmitAndCancelBeforeEffect(string request)
    {
        Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), _invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty, new IdentityEnvelope(_agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));
        Runtime.Advance(new AdvanceBudget(1, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));
        Runtime.Control.RequestCancel(new RequestId(request));
        AdvanceUntilIdle();
    }

    internal void TearDown()
    {
        Runtime.Control.TearDownIncarnation();
        AdvanceUntilIdle();
    }

    internal void ArmWaitWithTimeout(long timeoutAtLogicalTime)
    {
        Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime, new WaitObserver());
        AdvanceUntilIdle();
    }

    internal void AdvanceLogicalTime(long to)
    {
        _logicalNow = to;
        AdvanceUntilIdle();
    }

    internal void EvaluateAssertion()
    {
        Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countIsFive, CountIsFiveDefinition()) }), _agent, new AssertionObserver()));
        AdvanceUntilIdle();
    }

    internal void PublishCount(long count)
    {
        var answer = Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), EventCausation.OfRequest(new RequestId("pub-cause"))));
        Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
        AdvanceUntilIdle();
    }

    internal byte[] Artifact() => Store.ReadAll(_recording.Value, _limits.MaxArtifactBytes);

    private void AdvanceUntilIdle(int maxAdvances = 24)
    {
        for (var i = 0; i < maxAdvances; i++)
        {
            var report = Runtime.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));
            if (!report.WorkRemaining)
            {
                return;
            }
        }

        throw new InvalidOperationException("The kernel did not become idle.");
    }
}
