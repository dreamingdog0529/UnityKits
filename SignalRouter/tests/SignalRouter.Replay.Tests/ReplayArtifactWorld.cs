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
    internal const string AgentDomain = "agent-domain";
    internal const string RecordDomain = "record-domain";
    internal const string RecordViewId = "record-standard";
    internal const string RedactionPolicyId = "default-redaction";
    internal const string AppliedProfile = "Applied";

    internal static readonly byte[] _redactionKey = new byte[] { 9, 9, 9, 9 };
    internal static readonly Principal _agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");
    internal static readonly CapabilityId _invoke = new("Invoke");
    internal static readonly RecordedPredicateDescriptor _countIsFive = new("countIsFive");

    internal static readonly SessionReadLimits _limits = new(maxSessionBytes: 8L * 1024 * 1024, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);

    internal static PredicateDefinition CountIsFiveDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(5L))) }));

    internal static ReplayComparisonProfile Profile(string? version = null) =>
        new(
            "strict",
            version ?? ContractGrammar.DefaultVersion,
            RecordViewId,
            ContractGrammar.DefaultVersion,
            "root",
            RedactionPolicyId,
            ReplayComparisonProfile.MatchByAuthorKey,
            ImmutableArray<ComparedNodeRule>.Empty,
            ImmutableArray<ComparedSourceRule>.Empty,
            ImmutableArray<ItemKeyRule>.Empty,
            ImmutableArray<CollectionRule>.Empty,
            ImmutableArray<NormalizationRule>.Empty,
            requireCompleteForScope: false,
            ImmutableArray<ExtensionPolicy>.Empty,
            ImmutableArray<string>.Empty
        );

    private sealed class Executor : ISideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal List<SideEffectRequest> Requests { get; } = new();

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectResolution Execute(SideEffectRequest request)
        {
            Requests.Add(request);
            return SideEffectResolution.Accepted();
        }

        public void RequestCancel(OperationId operationId) { }

        internal void CompleteLast()
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].OperationId, SideEffectResolution.Succeeded(new CompletionEvidence(AppliedProfile, CompletionEvidenceKind.Applied)), continuations: null));
        }

        internal void CompleteCancelledLast()
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].OperationId, SideEffectResolution.Cancelled(CancellationPhase.DuringEffect, "PartialEffect"), continuations: null));
        }
    }

    internal sealed class AutoCompletingExecutor : ISideEffectExecutor
    {
        private ISideEffectCompletionSink? _sink;

        internal SignalRouterKernel? Kernel { get; set; }

        internal long? PublishCountOnEffect { get; set; }

        public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

        public void Detach() => _sink = null;

        public SideEffectResolution Execute(SideEffectRequest request)
        {
            if (PublishCountOnEffect.HasValue)
            {
                var answer = Kernel!.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(PublishCountOnEffect.Value)) })), EventCausation.OfOperation(request.OperationId)));
                Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
            }

            _sink!.ReportCompletion(new SideEffectCompletion(request.OperationId, SideEffectResolution.Succeeded(new CompletionEvidence(AppliedProfile, CompletionEvidenceKind.Applied)), continuations: null));
            return SideEffectResolution.Accepted();
        }

        public void RequestCancel(OperationId operationId) { }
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

    private sealed class FixedClock : IMonotonicClock
    {
        public long Now => 0;
    }

    private readonly Executor _executor = new();
    private readonly LifecycleObserver _observer = new();
    private OperationId _recording;
    private long _logicalNow = 100;

    internal SignalRouterKernel Kernel { get; }

    internal InMemorySessionStore Store { get; } = new();

    internal string SessionId => _recording.Value;

    internal ReplayArtifactWorld(bool sensitiveArgument = false, ExternalMutationPolicy externalMutationPolicy = ExternalMutationPolicy.BarrierContinue, long? autoPublishCount = null)
    {
        var recorder = new DurableSessionRecorder(Store, new RecordingOptions(Profile(), allowNonDurableStore: true, externalMutationPolicy: externalMutationPolicy));
        Kernel = BuildKernel(recorder, sensitiveArgument, "incarnation-1");
        if (autoPublishCount.HasValue)
        {
            var auto = new AutoCompletingExecutor { Kernel = Kernel, PublishCountOnEffect = autoPublishCount };
            Kernel.Start(auto);
        }
        else
        {
            Kernel.Start(_executor);
        }
    }

    internal static SignalRouterKernel BuildKernel(ISessionRecorder? recorder, bool sensitiveArgument, string instanceId)
    {
        var options = new SignalRouterOptions
        {
            Clock = new FixedClock(),
            InstanceId = instanceId,
            StateCodec = new DeterministicStateCodec(),
            Recorder = recorder ?? NullSessionRecorder.Instance,
            Security = new SecurityOptions(defaultRecordDomain: RecordDomain, principalDomains: new Dictionary<string, string> { [Principal.WellKnownKinds.AgentSession] = AgentDomain }),
            Redaction = new RedactionOptions(_redactionKey, RedactionPolicyId),
            Logger = NullLogger<SignalRouterKernel>.Instance,
        };
        var kernel = new SignalRouterKernel(options);
        kernel.Registry.RegisterCapability(new CapabilityDescriptor(_invoke, sensitiveArgument ? new ArgumentSchema(ImmutableArray.CreateRange(new[] { new ArgumentField("token", FieldType.String, required: true, Sensitivity.Sensitive) })) : ArgumentSchema.Empty, precondition: null, completionProfile: AppliedProfile, postcondition: null));
        kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordViewId, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        kernel.Registry.RegisterNode(new NodeRegistration("save", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { AgentDomain, RecordDomain }))));
        kernel.Registry.RegisterStateSource(new StateSourceRegistration("inventory", new StateSourceContractDescriptor("inventory", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));
        return kernel;
    }

    internal void Open()
    {
        _recording = Kernel.Recording.Start(new RecordingOpenRequest("strict", RecordViewId, "root", RedactionPolicyId, ImmutableArray.CreateRange(new[] { _countIsFive })), _observer);
        AdvanceUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Opened"));
    }

    internal void Close()
    {
        Kernel.Recording.Stop(_recording, _observer);
        AdvanceUntilIdle();
        Assert.That(_observer.Answers, Does.Contain("Closed"));
    }

    internal void SubmitAuto(string operation, InvocationPayload? payload = null)
    {
        Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey("save"), payload ?? InvocationPayload.Empty, new InvocationContext(_agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operation)));
        AdvanceUntilIdle();
    }

    internal void ArmWait()
    {
        Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, long.MaxValue, new WaitObserver());
        AdvanceUntilIdle();
    }

    internal void SubmitAndComplete(string operation, InvocationPayload? payload = null)
    {
        Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey("save"), payload ?? InvocationPayload.Empty, new InvocationContext(_agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operation)));
        AdvanceUntilIdle();
        _executor.CompleteLast();
        AdvanceUntilIdle();
    }

    internal void SubmitWithoutCompleting(string operation)
    {
        Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey("save"), InvocationPayload.Empty, new InvocationContext(_agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operation)));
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
        Kernel.ReportObservedExternal(new ObservedExternalReport(hint, null, null));
        AdvanceUntilIdle();
    }

    internal void SubmitAndCancelBeforeEffect(string operation)
    {
        Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey("save"), InvocationPayload.Empty, new InvocationContext(_agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operation)));
        Kernel.Advance(new AdvanceBudget(1, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));
        Kernel.Cancel(new OperationId(operation));
        AdvanceUntilIdle();
    }

    internal void TearDown()
    {
        Kernel.TearDown();
        AdvanceUntilIdle();
    }

    internal void ArmWaitWithTimeout(long timeoutAtLogicalTime)
    {
        Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime, new WaitObserver());
        AdvanceUntilIdle();
    }

    internal void AdvanceLogicalTime(long to)
    {
        _logicalNow = to;
        AdvanceUntilIdle();
    }

    internal void EvaluateAssertion()
    {
        Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countIsFive, CountIsFiveDefinition()) }), _agent, new AssertionObserver()));
        AdvanceUntilIdle();
    }

    internal void PublishCount(long count)
    {
        var answer = Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), EventCausation.OfOperation(new OperationId("pub-cause"))));
        Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
        AdvanceUntilIdle();
    }

    internal byte[] SessionBytes() => Store.ReadAll(_recording.Value, _limits.MaxSessionBytes);

    internal static ReplayOptions OptionsFor(byte[] sessionData, ReplayComparisonProfile? profile = null, ISecretReferenceResolver? secretResolver = null, ReplayMode mode = ReplayMode.StrictSemantic, SessionProvenance provenance = SessionProvenance.Trusted, bool acceptUntrusted = false, SessionReadLimits? readLimits = null, IReadOnlyList<long>? requiredAssertions = null)
    {
        var reading = SessionReader.Read(sessionData, _limits);
        var opened = reading.Checkpoints[0];
        return new ReplayOptions
        {
            ComparisonProfile = profile ?? Profile(),
            AllowedCompletionBindings = opened.CompletionBindings,
            AllowedStateSources = opened.StateSourceContracts,
            AllowedPredicates = ImmutableArray.Create(new PredicateAllowlistEntry(_countIsFive, CountIsFiveDefinition())),
            SecretResolver = secretResolver,
            Mode = mode,
            Provenance = provenance,
            AcceptUntrustedSessions = acceptUntrusted,
            ReadLimits = readLimits ?? _limits,
            RedactionKey = _redactionKey,
            RequiredAssertions = requiredAssertions,
        };
    }

    private void AdvanceUntilIdle(int maxAdvances = 24)
    {
        for (var i = 0; i < maxAdvances; i++)
        {
            var report = Kernel.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));
            if (!report.WorkRemaining)
            {
                return;
            }
        }

        throw new InvalidOperationException("The kernel did not become idle.");
    }
}
