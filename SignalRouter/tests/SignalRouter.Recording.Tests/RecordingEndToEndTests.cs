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
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Recording.Tests;

public sealed class RecordingEndToEndTests
{
    private static readonly string[] _expected3 = new[] { "OpenRefused:OpenFailed" };
    private static readonly string[] _expected2 = new[] { "Opened", "Closed" };
    private static readonly string[] _expected = new[] { "Opened" };
    private static readonly SecurityDomainId _agentDomain = new("agent-domain");
    private static readonly SecurityDomainId _recordDomain = new("record-domain");
    private static readonly Principal _agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");
    private static readonly CapabilityRef _invoke = new(new CapabilityId("Invoke"), new ContractVersion(1, 0));
    private static readonly CompletionProfileRef _applied = new(new CompletionProfileId("Applied"), new ContractVersion(1, 0));
    private static readonly ViewContractRef _recordView = new(new ViewContractId("record-standard"), new ContractVersion(1, 0));

    private static readonly RecordedPredicateRef _countIsFive = new(new RecordedPredicateId("countIsFive"), new ContractVersion(1, 0));

    private static PredicateDefinition CountIsFiveDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(5L))) }));

    private static readonly ArtifactReadLimits _limits = new(maxArtifactBytes: 8L * 1024 * 1024, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);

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

        internal void CompleteLastWithContinuations(ImmutableArray<ContinuationRequest> continuations)
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].Permit, SideEffectResolution.Succeeded(new CompletionEvidence(_applied, CompletionEvidenceKind.Applied, default)), continuations));
        }
    }

    private sealed class Observer : IRecordingObserver
    {
        internal List<string> Answers { get; } = new();

        internal RecordingCloseReason? ClosedReason { get; private set; }

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) => Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason)
        {
            ClosedReason = reason;
            Answers.Add("Closed");
        }

        public void OnFailed(OperationId recording, string reasonCode) => Answers.Add("Failed:" + reasonCode);
    }

    private sealed class World
    {
        internal KernelRuntime Runtime { get; }

        internal Executor Executor { get; } = new();

        internal MemoryArtifactStore Store { get; } = new();

        internal DurableEvidenceCoordinator Coordinator { get; }

        private long _logicalNow = 100;

        internal World(RecordingCoordinatorOptions? options = null, ISampledSourceReader? sampledReader = null)
        {
            Coordinator = new DurableEvidenceCoordinator(Store, options ?? new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true));
            var kernelOptions = new KernelOptions(new ManualClock(), new byte[] { 9, 9, 9, 9 }, ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, _agentDomain) }), _recordDomain, deterministicStateCodec: new DeterministicStateCodec());
            Runtime = new KernelRuntime(new RuntimeIncarnationId("incarnation-1"), kernelOptions, NullLogger<KernelRuntime>.Instance, Coordinator);
            Runtime.Bootstrap.RegisterCapability(new CapabilityDescriptor(_invoke, ArgumentSchema.Empty, precondition: null, _applied, postcondition: null));
            Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
            Runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("save"), NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { _agentDomain, _recordDomain }))));
            Runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("inventory"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));
            if (sampledReader != null)
            {
                Runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("gauge"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("gauge"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("level", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 256), StateSourceClass.Sampled, sampledReader, freshnessBoundLogicalTime: long.MaxValue));
            }

            Runtime.Start(Executor);
        }

        internal void PublishCount(long count, EventCausation causation)
        {
            var answer = Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), causation));
            Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
        }

        internal void Submit(string request) => Runtime.Ingress.Submit(new IntentSubmission(new RequestId(request), _invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty, new IdentityEnvelope(_agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer: null));

        internal void AdvanceOnce() => Runtime.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));

        internal void AdvanceUntilIdle(int maxAdvances = 24)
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

        private sealed class ManualClock : IMonotonicClock
        {
            public long Now => 0;
        }
    }

    private static ReplayComparisonProfile Profile() => new(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("strict"), new ContractVersion(1, 0)), _recordView, "root", new RedactionPolicyId("default-redaction"), ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: true, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<ContractVersion>.Empty);

    private static RecordingOpenRequest OpenRequest() => new(Profile().Reference, _recordView, "root", new RedactionPolicyId("default-redaction"), ImmutableArray.CreateRange(new[] { _countIsFive }));

    [Test]
    public void ARecordedSessionReadsBackAndClassifiesCompleted()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True);

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.TruncatedTail, Is.False);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Profile, Is.Not.Null);
        Assert.That(result.Cuts.Length, Is.EqualTo(5), "E1, E2, E3, E4, E7 — one admitted interaction");
        Assert.That(result.Cuts[0], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[1], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[2], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[3], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[4], Is.InstanceOf<EvidenceCut>());

        var classification = EvidenceRules.ClassifyArtifact(result.Facts);
        Assert.That(classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "the vertical proof: record → read → the real decision tables answer Completed");

        var terminal = (EvidenceCut)result.Cuts[3];
        Assert.That(terminal.Outcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(terminal.CompletionEvidence, Is.Not.Null);
        Assert.That(result.TryGetBlob(terminal.AfterView, out _), Is.True, "the after-view blob is carried and digest-verified");
    }

    [Test]
    public void PreOpenWorkIsVacuousAndNeverEntersTheArtifact()
    {
        var world = new World();
        world.Submit("r-before");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.Cuts.Length, Is.EqualTo(2), "E1 and E7 only — pre-open cuts persist nowhere");
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void AnE4SinkFaultLeavesTheTerminalStandingAndDegradesTheArtifact()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault); // E4 のカットです
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        var query = world.Runtime.Queries.Query(new RequestId("r-1"), _agent);
        Assert.That(query, Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));

        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"));

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void E2FaultRefusesOnlyThatAcceptanceAndTheArtifactKeepsWriting()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault); // r-1 の E2 のカットです
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        Assert.That(world.Executor.Requests, Is.Empty, "the faulted E2 refuses that acceptance — the effect never runs");
        Assert.That(world.Runtime.Queries.Query(new RequestId("r-1"), _agent), Is.EqualTo(QueryAnswer.OutcomeUnknown), "the refused acceptance leaves no terminal standing — it was never accepted");

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2), "the coordinator drives the degraded close itself once the fence has drained");
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"), "the fault degrades the artifact — it does not silently continue as if nothing happened");
        Assert.That(world.Runtime.Queries.Query(new RequestId("r-2"), _agent), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the kernel itself kept working — only the one acceptance was refused");

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Cuts.Length, Is.EqualTo(2), "E1 and E7 — the refused acceptance left no cuts, and E7 was still written");
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));

        var second = new Observer();
        var secondRecording = world.Runtime.Recording.OpenRecording(OpenRequest(), second);
        world.AdvanceUntilIdle();
        world.Submit("r-3");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Runtime.Recording.CloseRecording(secondRecording, second);
        world.AdvanceUntilIdle();
        Assert.That(second.ClosedReason!.Value.IsFulld, Is.True, "the writer keeps being written to — the next recording is unaffected");
        var secondResult = ArtifactReader.Read(world.Store.ReadAll(secondRecording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(EvidenceRules.ClassifyArtifact(secondResult.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void ClosingCompletedWithAnUnresolvedContinuationPromiseFailsFast()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        var continuations = ImmutableArray.CreateRange(new[] { new ContinuationRequest(_invoke, TargetReference.ForKey(new AuthorKey("save")), InvocationPayload.Empty) });
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed); // 親の E4 のカットです
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault); // 子の E2 のカットです — 約束は未解決のまま残ります
        world.Executor.CompleteLastWithContinuations(continuations);
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        Assert.That(observer.ClosedReason, Is.Not.Null, "the close answered");
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False, "closing as Completed with an unresolved continuation promise is refused fast on the writer side");

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed), "no reader would be asked to overturn a Completed claim that was never written");
    }

    [Test]
    public void FailedCloseCommitEndsTheCoordinatorAndLeavesNoWriter()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault); // E7 のコミットです
        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Does.Not.Contain("Closed"), "the failed close commit never answers Closed");

        var second = new Observer();
        var secondRecording = world.Runtime.Recording.OpenRecording(OpenRequest(), second);
        world.AdvanceUntilIdle();
        Assert.That(second.Answers, Is.EqualTo(_expected), "a fresh recording opens — no writer was left behind to swallow it");

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Runtime.Recording.CloseRecording(secondRecording, second);
        world.AdvanceUntilIdle();
        Assert.That(second.Answers, Is.EqualTo(_expected2));
        Assert.That(second.ClosedReason!.Value.IsFulld, Is.True);

        var result = ArtifactReader.Read(world.Store.ReadAll(secondRecording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void TimelineEventThatCannotBeWrittenIsCountedLostWithNoRetry()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4));
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        foreach (var count in new long[] { 1, 2, 3 })
        {
            world.PublishCount(count, EventCausation.OfRequest(new RequestId("r-c")));
            world.AdvanceUntilIdle();
        }

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True, "lost timeline events are not a retry obligation — the close does not wait for them");

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(1), "the losses coalesce into a single gap marker");
        Assert.That(result.Timeline[0].Kind, Is.EqualTo(TimelineRecordKinds.Gap));
        Assert.That(result.Timeline[0].DroppedCount, Is.EqualTo(3), "every unwritable poll is counted lost");
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void DedupHitNeverTurnsADeepDeltaIntoANewCheckpoint()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-seed")));
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfRequest(new RequestId("r-1")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-2")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True);

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var firstPermit = (EvidenceCut)result.Cuts[2];
        var secondTerminal = (EvidenceCut)result.Cuts[6];
        Assert.That(secondTerminal.AfterView, Is.EqualTo(firstPermit.BeforeView), "returning to an already-carried state is a dedup hit on the same ContentId");
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2), "the dedup hit wrote neither a new delta nor a new full checkpoint for the repeated state");
        Assert.That(result.TryGetBlob(secondTerminal.AfterView, out _), Is.True);
    }

    [Test]
    public void CapacityClosesIncompleteSizeLimit()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), maxArtifactBytes: 4096, maxEventCount: 4, allowNonDurableStore: true));
        var observer = new Observer();
        world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Submit("r-2");
        world.AdvanceUntilIdle();
        if (world.Executor.Requests.Count > 1)
        {
            world.Executor.CompleteLast();
        }

        world.AdvanceUntilIdle();

        Assert.That(observer.Answers, Does.Contain("Closed"));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SizeLimit"));
    }

    private sealed class WaitObserver : IWaitObserver
    {
        internal List<PredicateResolution> Resolutions { get; } = new();

        public void OnResolved(OperationId operation, PredicateResolution resolution) => Resolutions.Add(resolution);
    }

    private sealed class AssertionObserver : IAssertionObserver
    {
        internal ImmutableArray<PredicateEvaluationResult>? Results { get; private set; }

        public void OnEvaluated(ImmutableArray<PredicateEvaluationResult> results) => Results = results;
    }

    [Test]
    public void WaitAssertionAndBarrierEvidenceReadsBackAndClassifiesCompleted()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        var waitObserver = new WaitObserver();
        world.Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.Empty);

        world.PublishCount(5, EventCausation.OfRequest(new RequestId("r-cause")));
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.EqualTo(new[] { PredicateResolution.Satisfied }));

        var assertionObserver = new AssertionObserver();
        world.Runtime.Control.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countIsFive, CountIsFiveDefinition()) }), _agent, assertionObserver));
        world.AdvanceUntilIdle();
        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));

        world.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True);

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.TruncatedTail, Is.False);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Cuts.Length, Is.EqualTo(6), "E1, E6a, E6b, E8, E5, E7");
        Assert.That(result.Cuts[0], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[1], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[2], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[3], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[4], Is.InstanceOf<EvidenceCut>());
        Assert.That(result.Cuts[5], Is.InstanceOf<EvidenceCut>());

        var armed = (EvidenceCut)result.Cuts[1];
        Assert.That(armed.Predicate, Is.EqualTo(_countIsFive));
        Assert.That(armed.Operands, Is.EqualTo(PredicateCanonicalizer.DigestOf(CountIsFiveDefinition())), "replay verifies the digest against its allowlisted catalog (ADR 0015)");
        Assert.That(armed.ViewScope, Is.EqualTo(_recordView));
        Assert.That(armed.ObservationScope, Is.EqualTo("root"));
        Assert.That(armed.ArmedSequence, Is.EqualTo(new ViewSequence(0)));

        var resolved = (EvidenceCut)result.Cuts[2];
        Assert.That(resolved.Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(resolved.ResolvedSequence, Is.EqualTo(new ViewSequence(1)));
        Assert.That(result.TryGetBlob(resolved.WitnessOrFinalObservation, out _), Is.True, "the witness blob is carried and digest-verified (guarantees.md §5.6)");

        var assertion = (EvidenceCut)result.Cuts[3];
        Assert.That(assertion.PredicateOutcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(assertion.View, Is.EqualTo(_recordView));
        Assert.That(result.TryGetBlob(assertion.Snapshot, out _), Is.True, "the evaluated snapshot blob is carried (guarantees.md §5.10)");

        var barrier = (EvidenceCut)result.Cuts[4];
        Assert.That(barrier.SourceHint, Is.EqualTo("external-effect"));
        Assert.That(barrier.LastKnownCleanCut, Is.EqualTo(new EvidenceSequence(3)));
        Assert.That(barrier.FirstObservedCut, Is.EqualTo(new EvidenceSequence(4)));
        Assert.That(barrier.ContaminatedRequests.Length, Is.EqualTo(0));

        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "barrier-continue keeps the artifact structurally complete (guarantees.md §5.5)");
    }

    [Test]
    public void TheTerminatePolicyClosesIncompleteExternalMutation()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, externalMutationPolicy: ExternalMutationPolicy.Terminate));
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        world.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("ExternalMutation"));

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.Cuts.Length, Is.EqualTo(3), "E1, E5, E7");
        Assert.That(result.Cuts[1], Is.InstanceOf<EvidenceCut>());
        var classification = EvidenceRules.ClassifyArtifact(result.Facts);
        Assert.That(classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));
    }

    [Test]
    public void ANonDurableStoreIsRefusedAtOpenByDefault()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile()));
        var observer = new Observer();
        world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected3));
    }

    [Test]
    public void AMismatchedProfileReferenceRefusesTheOpen()
    {
        var world = new World();
        var observer = new Observer();
        world.Runtime.Recording.OpenRecording(new RecordingOpenRequest(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("other"), new ContractVersion(1, 0)), _recordView, "root", new RedactionPolicyId("default-redaction")), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected3));
    }

    private (ArtifactReadResult Result, Observer Observer) RecordMutatingSession(World world)
    {
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-seed")));
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfRequest(new RequestId("r-1")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True);
        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
        return (result, observer);
    }

    [Test]
    public void ChangedStatesDeltaEncodeTheirBlobsAndReadBackVerified()
    {
        var world = new World();
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2));
        var permit = (EvidenceCut)result.Cuts[2];
        Assert.That(result.TryGetBlob(permit.BeforeView, out _), Is.True);
    }

    [Test]
    public void AZeroChainBoundWritesFullBlobsOnly()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, maxDeltaChainLength: 0));
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.Zero);
    }

    [Test]
    public void TheChainBoundForcesAPeriodicFullCheckpoint()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, maxDeltaChainLength: 1));
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(1));
    }

    [Test]
    public void AnUnchangedWatermarkReusesTheBeforeCheckpoint()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        foreach (var request in new[] { "r-1", "r-2" })
        {
            world.Submit(request);
            world.AdvanceUntilIdle();
            world.Executor.CompleteLast();
            world.AdvanceUntilIdle();
        }

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(((EvidenceCut)result.Cuts[2]).ReusedCheckpointBlob, Is.True);
        Assert.That(((EvidenceCut)result.Cuts[5]).ReusedCheckpointBlob, Is.True);
        Assert.That(result.DeltaBlobCount, Is.Zero);
    }

    [Test]
    public void AFailedOpenLeavesNoDeltaOrTokenStateBehind()
    {
        var world = new World();
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed); // ヘッダーです
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed); // プロファイルです
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed); // base blob です
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault); // E1 のカットです
        var refused = new Observer();
        world.Runtime.Recording.OpenRecording(OpenRequest(), refused);
        world.AdvanceUntilIdle();
        Assert.That(refused.Answers, Is.EqualTo(_expected3));

        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2));
    }

    [Test]
    public void APendingPermitDecisionNeverOutlivesItsWorld()
    {
        var control = new World();
        var controlObserver = new Observer();
        var controlRecording = control.Runtime.Recording.OpenRecording(OpenRequest(), controlObserver);
        control.AdvanceUntilIdle();
        control.Submit("r-1");
        control.AdvanceUntilIdle();
        control.Executor.CompleteLast();
        control.AdvanceUntilIdle();
        control.Runtime.Recording.CloseRecording(controlRecording, controlObserver);
        control.AdvanceUntilIdle();
        var controlResult = ArtifactReader.Read(control.Store.ReadAll(controlRecording.Value, _limits.MaxArtifactBytes), _limits);
        var quietWatermark = ((EvidenceCut)controlResult.Cuts[2]).Watermark;

        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed); // E2 のカットです
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.InFlight); // E3 のカットが待たされます
        world.Submit("r-1");
        world.AdvanceOnce();
        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-1")));
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var opened = (EvidenceCut)result.Cuts[0];
        var permit = (EvidenceCut)result.Cuts[2];
        if (permit.Watermark.Equals(quietWatermark))
        {
            Assert.That(permit.ReusedCheckpointBlob, Is.True);
            Assert.That(permit.BeforeView, Is.EqualTo(opened.BaseSnapshot));
        }
        else
        {
            Assert.That(permit.ReusedCheckpointBlob, Is.False, "a moved watermark voids the cached reuse decision");
            Assert.That(permit.BeforeView, Is.Not.EqualTo(opened.BaseSnapshot), "the committed permit must carry the fresh materialization");
            Assert.That(result.TryGetBlob(permit.BeforeView, out _), Is.True);
        }
    }

    private sealed class MovingSampledReader : ISampledSourceReader
    {
        internal long Level { get; set; }

        public SampledDocument? Read() => new SampledDocument(new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("level", FieldValue.Of(Level)) })), producedAtLogicalTime: 100);
    }

    [Test]
    public void SampledExposureDisablesTheInvalidationToken()
    {
        var reader = new MovingSampledReader { Level = 1 };
        var world = new World(sampledReader: reader);
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        reader.Level = 2;
        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var first = (EvidenceCut)result.Cuts[2];
        var second = (EvidenceCut)result.Cuts[5];
        Assert.That(second.BeforeView, Is.Not.EqualTo(first.BeforeView), "the moved gauge must be observed — a reused checkpoint here is unsound");
        Assert.That(second.ReusedCheckpointBlob, Is.False);
    }

    private static (ArtifactReadResult Result, long FileLength) RecordPollingSession(World world)
    {
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();

        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(5, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.EqualTo(new[] { PredicateResolution.Satisfied }));

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True, "the polling session must close Completed");

        var bytes = world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes);
        return (ArtifactReader.Read(bytes, _limits), bytes.LongLength);
    }

    [Test]
    public void UnsatisfiedWaitPollsLandOnTheTimelineLane()
    {
        var (result, _) = RecordPollingSession(new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4096)));
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(2), "two unsatisfied polls, then E6b");
        foreach (var entry in result.Timeline)
        {
            Assert.That(entry.Kind, Is.EqualTo(TimelineRecordKinds.WaitPoll));
            Assert.That(entry.Predicate, Is.EqualTo(_countIsFive));
        }

        Assert.That(EvidenceRules.ClassifyArtifact(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "the timeline lane never bears on classification");
    }

    [Test]
    public void TimelineBytesNeverDisplaceEvidence()
    {
        var (control, controlLength) = RecordPollingSession(new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true)));
        Assert.That(control.Timeline.Length, Is.Zero);

        var (result, _) = RecordPollingSession(new World(new RecordingCoordinatorOptions(Profile(), maxArtifactBytes: controlLength, allowNonDurableStore: true, timelineByteBudget: 4096)));
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(2));
    }

    [Test]
    public void AnUnlimitedTimelineBudgetDoesNotOverflow()
    {
        var (result, _) = RecordPollingSession(new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: long.MaxValue)));
        Assert.That(result.Timeline.Length, Is.EqualTo(2), "an effectively unlimited lane records");
    }

    [Test]
    public void TheTimelineByteBudgetDropsAndMarksTheLoss()
    {
        var world = new World(new RecordingCoordinatorOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4));
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(1));
        Assert.That(result.Timeline[0].Kind, Is.EqualTo(TimelineRecordKinds.Gap));
        Assert.That(result.Timeline[0].DroppedCount, Is.EqualTo(2));
    }

    [Test]
    public void ADisabledTimelineLaneWritesNothing()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Runtime.Recording.OpenRecording(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Runtime.Control.ArmWait(_countIsFive, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfRequest(new RequestId("r-c")));
        world.AdvanceUntilIdle();

        world.Runtime.Recording.CloseRecording(recording, observer);
        world.AdvanceUntilIdle();

        var result = ArtifactReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxArtifactBytes), _limits);
        Assert.That(result.Timeline.Length, Is.Zero, "the lane is off by default — no gap either");
    }
}
