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

namespace UnityKits.SignalRouter.Sessions.Recording.Tests;

public sealed class RecordingEndToEndTests
{
    private static readonly string[] _expectedOpenRefused = new[] { "OpenRefused:OpenFailed" };
    private static readonly string[] _expectedOpenedClosed = new[] { "Opened", "Closed" };
    private static readonly string[] _expectedOpened = new[] { "Opened" };
    private static readonly PredicateResolution[] _expectedSatisfied = new[] { PredicateResolution.Satisfied };
    private static readonly long[] _pollCounts = new long[] { 1, 2, 3 };
    private static readonly string[] _twoRequests = new[] { "r-1", "r-2" };

    private const string AgentDomain = "agent-domain";
    private const string RecordDomain = "record-domain";
    private const string RecordViewId = "record-standard";
    private const string RedactionPolicyId = "default-redaction";
    private const string AppliedProfile = "Applied";

    private static readonly Principal _agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");
    private static readonly CapabilityId _invoke = new("Invoke");
    private static readonly RecordedPredicateDescriptor _countIsFive = new("countIsFive");

    private static PredicateDefinition CountIsFiveDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("sources/inventory/count"), ComparisonOperator.Eq, PredicateOperand.Of(5L))) }));

    private static readonly SessionReadLimits _limits = new(maxSessionBytes: 8L * 1024 * 1024, maxRecordCount: 4096, maxRecordBytes: 1024 * 1024, maxBlobBytes: 1024 * 1024, maxStringLength: 64 * 1024);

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

        internal void CompleteLastWithContinuations(ImmutableArray<ContinuationRequest> continuations)
        {
            _sink!.ReportCompletion(new SideEffectCompletion(Requests[^1].OperationId, SideEffectResolution.Succeeded(new CompletionEvidence(AppliedProfile, CompletionEvidenceKind.Applied)), continuations));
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
        internal SignalRouterKernel Kernel { get; }

        internal Executor Executor { get; } = new();

        internal InMemorySessionStore Store { get; } = new();

        internal DurableSessionRecorder Recorder { get; }

        private long _logicalNow = 100;

        internal World(RecordingOptions? options = null, ISampledSourceReader? sampledReader = null)
        {
            Recorder = new DurableSessionRecorder(Store, options ?? new RecordingOptions(Profile(), allowNonDurableStore: true));
            var kernelOptions = new SignalRouterOptions
            {
                Clock = new FixedClock(),
                InstanceId = "incarnation-1",
                StateCodec = new DeterministicStateCodec(),
                Recorder = Recorder,
                Security = new SecurityOptions(defaultRecordDomain: RecordDomain, principalDomains: new Dictionary<string, string> { [Principal.WellKnownKinds.AgentSession] = AgentDomain }),
                Redaction = new RedactionOptions(new byte[] { 9, 9, 9, 9 }, RedactionPolicyId),
                Logger = NullLogger<SignalRouterKernel>.Instance,
            };
            Kernel = new SignalRouterKernel(kernelOptions);
            Kernel.Registry.RegisterCapability(new CapabilityDescriptor(_invoke, ArgumentSchema.Empty, precondition: null, completionProfile: AppliedProfile, postcondition: null));
            Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordViewId, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
            Kernel.Registry.RegisterNode(new NodeRegistration("save", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { AgentDomain, RecordDomain }))));
            Kernel.Registry.RegisterStateSource(new StateSourceRegistration("inventory", new StateSourceContractDescriptor("inventory", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));
            if (sampledReader != null)
            {
                Kernel.Registry.RegisterStateSource(new StateSourceRegistration("gauge", new StateSourceContractDescriptor("gauge", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("level", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 256), StateSourceClass.Sampled, sampledReader, freshnessBoundLogicalTime: long.MaxValue));
            }

            Kernel.Start(Executor);
        }

        internal void PublishCount(long count, EventCausation causation)
        {
            var answer = Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), causation));
            Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
        }

        internal void Submit(string operation) => Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey("save"), InvocationPayload.Empty, new InvocationContext(_agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId(operation)));

        internal void AdvanceOnce() => Kernel.Advance(new AdvanceBudget(64, long.MaxValue, new LogicalTime(_logicalNow++), FramePhase.Update));

        internal void AdvanceUntilIdle(int maxAdvances = 24)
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

        private sealed class FixedClock : IMonotonicClock
        {
            public long Now => 0;
        }
    }

    private static ReplayComparisonProfile Profile() =>
        new(
            "strict",
            ContractGrammar.DefaultVersion,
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
            requireCompleteForScope: true,
            ImmutableArray<ExtensionPolicy>.Empty,
            ImmutableArray<string>.Empty
        );

    private static RecordingOpenRequest OpenRequest() => new("strict", RecordViewId, "root", RedactionPolicyId, ImmutableArray.CreateRange(new[] { _countIsFive }));

    [Test]
    public void ARecordedSessionReadsBackAndClassifiesCompleted()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpened));

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenedClosed));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True);

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.TruncatedTail, Is.False);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Profile, Is.Not.Null);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(5), "E1, E2, E3, E4, E7 — one admitted interaction");
        Assert.That(result.Checkpoints[0].Kind, Is.EqualTo(CheckpointKind.RecordingOpened));
        Assert.That(result.Checkpoints[1].Kind, Is.EqualTo(CheckpointKind.Admitted));
        Assert.That(result.Checkpoints[2].Kind, Is.EqualTo(CheckpointKind.SideEffectDispatched));
        Assert.That(result.Checkpoints[3].Kind, Is.EqualTo(CheckpointKind.Terminal));
        Assert.That(result.Checkpoints[4].Kind, Is.EqualTo(CheckpointKind.RecordingClosed));

        var classification = EvidenceRules.ClassifySession(result.Facts);
        Assert.That(classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "the vertical proof: record → read → the real decision tables answer Completed");

        var terminal = result.Checkpoints[3];
        Assert.That(terminal.Outcome, Is.EqualTo(InteractionOutcome.Succeeded));
        Assert.That(terminal.CompletionEvidence, Is.Not.Null);
        Assert.That(result.TryGetBlob(terminal.AfterViewDigest, out _), Is.True, "the after-view blob is carried and digest-verified");
    }

    [Test]
    public void PreOpenWorkIsVacuousAndNeverEntersTheSession()
    {
        var world = new World();
        world.Submit("r-before");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(2), "E1 and E7 only — pre-open checkpoints persist nowhere");
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void AnE4SinkFaultLeavesTheTerminalStandingAndDegradesTheSession()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        var query = world.Kernel.GetOperation(new OperationId("r-1"), _agent);
        Assert.That(query, Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));

        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenedClosed));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"));

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void E2FaultRefusesOnlyThatAcceptanceAndTheSessionKeepsWriting()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpened));

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        Assert.That(world.Executor.Requests, Is.Empty, "the faulted E2 refuses that acceptance — the effect never runs");
        Assert.That(world.Kernel.GetOperation(new OperationId("r-1"), _agent), Is.EqualTo(QueryAnswer.OutcomeUnknown), "the refused acceptance leaves no terminal standing — it was never accepted");

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenedClosed), "the recorder drives the degraded close itself once the fence has drained");
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SinkFault"), "the fault degrades the session — it does not silently continue as if nothing happened");
        Assert.That(world.Kernel.GetOperation(new OperationId("r-2"), _agent), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)), "the kernel itself kept working — only the one acceptance was refused");

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(2), "E1 and E7 — the refused acceptance left no checkpoints, and E7 was still written");
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));

        var second = new Observer();
        var secondRecording = world.Kernel.Recording.Start(OpenRequest(), second);
        world.AdvanceUntilIdle();
        world.Submit("r-3");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Kernel.Recording.Stop(secondRecording, second);
        world.AdvanceUntilIdle();
        Assert.That(second.ClosedReason!.Value.IsCompleted, Is.True, "the writer keeps being written to — the next recording is unaffected");
        var secondResult = SessionReader.Read(world.Store.ReadAll(secondRecording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(EvidenceRules.ClassifySession(secondResult.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void ClosingCompletedWithAnUnresolvedContinuationPromiseFailsFast()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Submit("r-1");
        world.AdvanceUntilIdle();
        var continuations = ImmutableArray.CreateRange(new[] { new ContinuationRequest(_invoke, TargetReference.ForKey("save"), InvocationPayload.Empty) });
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.Executor.CompleteLastWithContinuations(continuations);
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        Assert.That(observer.ClosedReason, Is.Not.Null, "the close answered");
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False, "closing as Completed with an unresolved continuation promise is refused fast on the writer side");

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.Not.EqualTo(RecordingOutcomeKind.Completed), "no reader would be asked to overturn a Completed claim that was never written");
    }

    [Test]
    public void FailedCloseCommitEndsTheRecorderAndLeavesNoWriter()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Does.Not.Contain("Closed"), "the failed close commit never answers Closed");

        var second = new Observer();
        var secondRecording = world.Kernel.Recording.Start(OpenRequest(), second);
        world.AdvanceUntilIdle();
        Assert.That(second.Answers, Is.EqualTo(_expectedOpened), "a fresh recording opens — no writer was left behind to swallow it");

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Kernel.Recording.Stop(secondRecording, second);
        world.AdvanceUntilIdle();
        Assert.That(second.Answers, Is.EqualTo(_expectedOpenedClosed));
        Assert.That(second.ClosedReason!.Value.IsCompleted, Is.True);

        var result = SessionReader.Read(world.Store.ReadAll(secondRecording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void TimelineEventThatCannotBeWrittenIsCountedLostWithNoRetry()
    {
        var world = new World(new RecordingOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4));
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        foreach (var count in _pollCounts)
        {
            world.PublishCount(count, EventCausation.OfOperation(new OperationId("r-c")));
            world.AdvanceUntilIdle();
        }

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True, "lost timeline events are not a retry obligation — the close does not wait for them");

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(1), "the losses coalesce into a single gap marker");
        Assert.That(result.Timeline[0].Kind, Is.EqualTo(TimelineRecordKinds.Gap));
        Assert.That(result.Timeline[0].DroppedCount, Is.EqualTo(3), "every unwritable poll is counted lost");
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
    }

    [Test]
    public void DedupHitNeverTurnsADeepDeltaIntoANewCheckpoint()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-seed")));
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfOperation(new OperationId("r-1")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Submit("r-2");
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-2")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True);

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var firstDispatch = result.Checkpoints[2];
        var secondTerminal = result.Checkpoints[6];
        Assert.That(secondTerminal.AfterViewDigest, Is.EqualTo(firstDispatch.BeforeViewDigest), "returning to an already-carried state is a dedup hit on the same Digest");
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2), "the dedup hit wrote neither a new delta nor a new full checkpoint for the repeated state");
        Assert.That(result.TryGetBlob(secondTerminal.AfterViewDigest, out _), Is.True);
    }

    [Test]
    public void CapacityClosesIncompleteSizeLimit()
    {
        var world = new World(new RecordingOptions(Profile(), maxSessionBytes: 4096, maxEventCount: 4, allowNonDurableStore: true));
        var observer = new Observer();
        world.Kernel.Recording.Start(OpenRequest(), observer);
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
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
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
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpened));

        var waitObserver = new WaitObserver();
        world.Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.Empty);

        world.PublishCount(5, EventCausation.OfOperation(new OperationId("r-cause")));
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.EqualTo(_expectedSatisfied));

        var assertionObserver = new AssertionObserver();
        world.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(_countIsFive, CountIsFiveDefinition()) }), _agent, assertionObserver));
        world.AdvanceUntilIdle();
        Assert.That(assertionObserver.Results!.Value[0].Outcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));

        world.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenedClosed));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True);

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.TruncatedTail, Is.False);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(6), "E1, E6a, E6b, E8, E5, E7");
        Assert.That(result.Checkpoints[0].Kind, Is.EqualTo(CheckpointKind.RecordingOpened));
        Assert.That(result.Checkpoints[1].Kind, Is.EqualTo(CheckpointKind.PredicateArmed));
        Assert.That(result.Checkpoints[2].Kind, Is.EqualTo(CheckpointKind.PredicateResolved));
        Assert.That(result.Checkpoints[3].Kind, Is.EqualTo(CheckpointKind.AssertionEvaluated));
        Assert.That(result.Checkpoints[4].Kind, Is.EqualTo(CheckpointKind.ExternalMutationBarrier));
        Assert.That(result.Checkpoints[5].Kind, Is.EqualTo(CheckpointKind.RecordingClosed));

        var armed = result.Checkpoints[1];
        Assert.That(armed.Predicate, Is.EqualTo(_countIsFive));
        Assert.That(armed.OperandsDigest, Is.EqualTo(PredicateCanonicalizer.DigestOf(CountIsFiveDefinition())));
        Assert.That(armed.ViewScopeId, Is.EqualTo(RecordViewId));
        Assert.That(armed.ObservationScope, Is.EqualTo("root"));
        Assert.That(armed.ArmedSequence, Is.EqualTo(0));

        var resolved = result.Checkpoints[2];
        Assert.That(resolved.Resolution, Is.EqualTo(PredicateResolution.Satisfied));
        Assert.That(resolved.ResolvedSequence, Is.EqualTo(1));
        Assert.That(result.TryGetBlob(resolved.WitnessOrFinalObservation, out _), Is.True, "the witness blob is carried and digest-verified");

        var assertion = result.Checkpoints[3];
        Assert.That(assertion.PredicateOutcome, Is.EqualTo(PredicateEvaluationOutcome.Satisfied));
        Assert.That(assertion.ViewId, Is.EqualTo(RecordViewId));
        Assert.That(result.TryGetBlob(assertion.SnapshotDigest, out _), Is.True, "the evaluated snapshot blob is carried");

        var barrier = result.Checkpoints[4];
        Assert.That(barrier.SourceHint, Is.EqualTo("external-effect"));
        Assert.That(barrier.LastKnownCleanCheckpoint, Is.EqualTo(3));
        Assert.That(barrier.FirstObservedCheckpoint, Is.EqualTo(4));
        Assert.That(barrier.ContaminatedOperations.Length, Is.EqualTo(0));

        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "barrier-continue keeps the session structurally complete");
    }

    [Test]
    public void TheTerminatePolicyClosesIncompleteExternalMutation()
    {
        var world = new World(new RecordingOptions(Profile(), allowNonDurableStore: true, externalMutationPolicy: ExternalMutationPolicy.Terminate));
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        world.Kernel.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        world.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenedClosed));
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("ExternalMutation"));

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.Checkpoints.Length, Is.EqualTo(3), "E1, E5, E7");
        Assert.That(result.Checkpoints[1].Kind, Is.EqualTo(CheckpointKind.ExternalMutationBarrier));
        var classification = EvidenceRules.ClassifySession(result.Facts);
        Assert.That(classification.Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Incomplete));
    }

    [Test]
    public void ANonDurableStoreIsRefusedAtOpenByDefault()
    {
        var world = new World(new RecordingOptions(Profile()));
        var observer = new Observer();
        world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenRefused));
    }

    [Test]
    public void AMismatchedProfileReferenceRefusesTheOpen()
    {
        var world = new World();
        var observer = new Observer();
        world.Kernel.Recording.Start(new RecordingOpenRequest("other", RecordViewId, "root", RedactionPolicyId), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpenRefused));
    }

    private (SessionReadResult Result, Observer Observer) RecordMutatingSession(World world)
    {
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expectedOpened));

        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-seed")));
        world.AdvanceUntilIdle();
        world.Submit("r-1");
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfOperation(new OperationId("r-1")));
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True);
        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed));
        return (result, observer);
    }

    [Test]
    public void ChangedStatesDeltaEncodeTheirBlobsAndReadBackVerified()
    {
        var world = new World();
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2));
        var dispatch = result.Checkpoints[2];
        Assert.That(result.TryGetBlob(dispatch.BeforeViewDigest, out _), Is.True);
    }

    [Test]
    public void AZeroChainBoundWritesFullBlobsOnly()
    {
        var world = new World(new RecordingOptions(Profile(), allowNonDurableStore: true, maxDeltaChainLength: 0));
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.Zero);
    }

    [Test]
    public void TheChainBoundForcesAPeriodicFullCheckpoint()
    {
        var world = new World(new RecordingOptions(Profile(), allowNonDurableStore: true, maxDeltaChainLength: 1));
        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(1));
    }

    [Test]
    public void AnUnchangedWatermarkReusesTheBeforeCheckpoint()
    {
        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        foreach (var request in _twoRequests)
        {
            world.Submit(request);
            world.AdvanceUntilIdle();
            world.Executor.CompleteLast();
            world.AdvanceUntilIdle();
        }

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Checkpoints[2].ReusedCheckpointBlob, Is.True);
        Assert.That(result.Checkpoints[5].ReusedCheckpointBlob, Is.True);
        Assert.That(result.DeltaBlobCount, Is.Zero);
    }

    [Test]
    public void AFailedOpenLeavesNoDeltaOrTokenStateBehind()
    {
        var world = new World();
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Fault);
        var refused = new Observer();
        world.Kernel.Recording.Start(OpenRequest(), refused);
        world.AdvanceUntilIdle();
        Assert.That(refused.Answers, Is.EqualTo(_expectedOpenRefused));

        var (result, _) = RecordMutatingSession(world);
        Assert.That(result.DeltaBlobCount, Is.EqualTo(2));
    }

    [Test]
    public void APendingDispatchDecisionNeverOutlivesItsWorld()
    {
        var control = new World();
        var controlObserver = new Observer();
        var controlRecording = control.Kernel.Recording.Start(OpenRequest(), controlObserver);
        control.AdvanceUntilIdle();
        control.Submit("r-1");
        control.AdvanceUntilIdle();
        control.Executor.CompleteLast();
        control.AdvanceUntilIdle();
        control.Kernel.Recording.Stop(controlRecording, controlObserver);
        control.AdvanceUntilIdle();
        var controlResult = SessionReader.Read(control.Store.ReadAll(controlRecording.Value, _limits.MaxSessionBytes), _limits);
        var quietWatermark = controlResult.Checkpoints[2].Watermark;

        var world = new World();
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.Committed);
        world.Store.ScriptedAnswers.Enqueue(WriteAnswer.InFlight);
        world.Submit("r-1");
        world.AdvanceOnce();
        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-1")));
        world.AdvanceUntilIdle();
        world.Executor.CompleteLast();
        world.AdvanceUntilIdle();
        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var opened = result.Checkpoints[0];
        var dispatch = result.Checkpoints[2];
        if (dispatch.Watermark == quietWatermark)
        {
            Assert.That(dispatch.ReusedCheckpointBlob, Is.True);
            Assert.That(dispatch.BeforeViewDigest, Is.EqualTo(opened.BaseSnapshotDigest));
        }
        else
        {
            Assert.That(dispatch.ReusedCheckpointBlob, Is.False, "a moved watermark voids the cached reuse decision");
            Assert.That(dispatch.BeforeViewDigest, Is.Not.EqualTo(opened.BaseSnapshotDigest), "the committed dispatch must carry the fresh snapshot");
            Assert.That(result.TryGetBlob(dispatch.BeforeViewDigest, out _), Is.True);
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
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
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

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        var first = result.Checkpoints[2];
        var second = result.Checkpoints[5];
        Assert.That(second.BeforeViewDigest, Is.Not.EqualTo(first.BeforeViewDigest), "the moved gauge must be observed — a reused checkpoint here is unsound");
        Assert.That(second.ReusedCheckpointBlob, Is.False);
    }

    private static (SessionReadResult Result, long FileLength) RecordPollingSession(World world)
    {
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();

        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(5, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();
        Assert.That(waitObserver.Resolutions, Is.EqualTo(_expectedSatisfied));

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();
        Assert.That(observer.ClosedReason!.Value.IsCompleted, Is.True, "the polling session must close Completed");

        var bytes = world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes);
        return (SessionReader.Read(bytes, _limits), bytes.LongLength);
    }

    [Test]
    public void UnsatisfiedWaitPollsLandOnTheTimelineLane()
    {
        var (result, _) = RecordPollingSession(new World(new RecordingOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4096)));
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(2), "two unsatisfied polls, then E6b");
        foreach (var entry in result.Timeline)
        {
            Assert.That(entry.Kind, Is.EqualTo(TimelineRecordKinds.WaitPoll));
            Assert.That(entry.Predicate, Is.EqualTo(_countIsFive));
        }

        Assert.That(EvidenceRules.ClassifySession(result.Facts).Outcome.Kind, Is.EqualTo(RecordingOutcomeKind.Completed), "the timeline lane never bears on classification");
    }

    [Test]
    public void TimelineBytesNeverDisplaceEvidence()
    {
        var (control, controlLength) = RecordPollingSession(new World(new RecordingOptions(Profile(), allowNonDurableStore: true)));
        Assert.That(control.Timeline.Length, Is.Zero);

        var (result, _) = RecordPollingSession(new World(new RecordingOptions(Profile(), maxSessionBytes: controlLength, allowNonDurableStore: true, timelineByteBudget: 4096)));
        Assert.That(result.IntegrityFailure, Is.False, result.IntegrityDetail);
        Assert.That(result.Timeline.Length, Is.EqualTo(2));
    }

    [Test]
    public void AnUnlimitedTimelineBudgetDoesNotOverflow()
    {
        var (result, _) = RecordPollingSession(new World(new RecordingOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: long.MaxValue)));
        Assert.That(result.Timeline.Length, Is.EqualTo(2), "an effectively unlimited lane records");
    }

    [Test]
    public void TheTimelineByteBudgetDropsAndMarksTheLoss()
    {
        var world = new World(new RecordingOptions(Profile(), allowNonDurableStore: true, timelineByteBudget: 4));
        var observer = new Observer();
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();
        world.PublishCount(2, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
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
        var recording = world.Kernel.Recording.Start(OpenRequest(), observer);
        world.AdvanceUntilIdle();

        var waitObserver = new WaitObserver();
        world.Kernel.ArmWait(_countIsFive.Id, CountIsFiveDefinition(), _agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        world.AdvanceUntilIdle();
        world.PublishCount(1, EventCausation.OfOperation(new OperationId("r-c")));
        world.AdvanceUntilIdle();

        world.Kernel.Recording.Stop(recording, observer);
        world.AdvanceUntilIdle();

        var result = SessionReader.Read(world.Store.ReadAll(recording.Value, _limits.MaxSessionBytes), _limits);
        Assert.That(result.Timeline.Length, Is.Zero, "the lane is off by default — no gap either");
    }
}
