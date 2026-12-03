using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class RecordingStateMachineTests
{
    private static readonly string[] _expected7 = new[] { "OpenRefused:AlreadyRecording" };
    private static readonly string[] _expected6 = new[] { "OpenRefused:UnknownRecordView" };
    private static readonly string[] _expected5 = new[] { "Opened", "Failed:IncarnationChanged" };
    private static readonly string[] _expected4 = new[] { "OpenRefused:CodecUnavailable" };
    private static readonly string[] _expected3 = new[] { "OpenRefused:NoRecordingCoordinator" };
    private static readonly string[] _expected2 = new[] { "Opened", "Closed" };
    private static readonly string[] _expected = new[] { "Opened" };
    private static readonly string[] _expectedE2Only = new[] { "E2" };
    private static readonly string[] _expectedE2ThenE4 = new[] { "E2", "E4" };
    private static readonly string[] _expectedOvertakeOrder = new[] { "E2", "E4", "E5", "E2" };

    internal sealed class ScriptedRecordingCoordinator : IRecordingCoordinator
    {
        internal IRecordObservationServices? Bound { get; private set; }

        internal EvidenceReadiness OpenAnswer { get; set; } = EvidenceReadiness.Ready;

        internal EvidenceReadiness CloseAnswer { get; set; } = EvidenceReadiness.Ready;

        internal EvidenceReadiness BarrierReadiness { get; set; } = EvidenceReadiness.Ready;

        internal OutcomeReason? BarrierCloseRequest { get; set; }

        internal EvidenceReadiness WaitArmedAnswer { get; set; } = EvidenceReadiness.Ready;

        internal EvidenceReadiness WaitResolvedAnswer { get; set; } = EvidenceReadiness.Ready;

        internal EvidenceReadiness AssertionAnswer { get; set; } = EvidenceReadiness.Ready;

        internal List<OpenEvidence> Opens { get; } = new();

        internal List<CloseEvidence> Closes { get; } = new();

        internal List<TerminalEvidence> Terminals { get; } = new();

        internal List<BarrierEvidence> Barriers { get; } = new();

        internal List<WaitArmedEvidence> ArmedWaits { get; } = new();

        internal List<WaitResolvedEvidence> ResolvedWaits { get; } = new();

        internal List<AssertionEvidence> Assertions { get; } = new();

        internal List<string> CommitOrder { get; } = new();

        internal bool TornDown { get; private set; }

        internal bool AddressableAtTeardown { get; private set; }

        public OutcomeReason? CloseRequested { get; set; }

        public RecordingAdmissionPolicy AdmissionPolicy => RecordingAdmissionPolicy.RefuseUnkeyedTargets;

        public List<WaitPollEvidence> WaitPolls { get; } = new List<WaitPollEvidence>();

        public void OfferWaitPoll(WaitPollEvidence evidence) => WaitPolls.Add(evidence);

        public void Bind(IRecordObservationServices services)
        {
            if (Bound != null)
            {
                throw new KernelFaultException("Bind is valid exactly once.");
            }

            Bound = services;
        }

        public EvidenceReadiness PrepareOpenEvidence(OpenEvidence evidence)
        {
            if (OpenAnswer == EvidenceReadiness.Ready)
            {
                Opens.Add(evidence);
            }

            return OpenAnswer;
        }

        public EvidenceReadiness CommitCloseEvidence(CloseEvidence evidence)
        {
            if (CloseAnswer == EvidenceReadiness.Ready)
            {
                Closes.Add(evidence);
            }

            return CloseAnswer;
        }

        public void NotifyTeardown()
        {
            TornDown = true;
            AddressableAtTeardown = Bound!.CanAddress;
        }

        public EvidenceReadiness PrepareAdmissionEvidence(AdmissionEvidence evidence)
        {
            CommitOrder.Add("E2");
            return EvidenceReadiness.Ready;
        }

        public EvidenceReadiness PrepareEffectPermit(PermitEvidence evidence) => EvidenceReadiness.Ready;

        public EvidenceReadiness CommitTerminalEvidence(TerminalEvidence evidence)
        {
            Terminals.Add(evidence);
            CommitOrder.Add("E4");
            return EvidenceReadiness.Ready;
        }

        public BarrierAnswer CommitExternalMutation(BarrierEvidence evidence)
        {
            if (BarrierReadiness == EvidenceReadiness.Ready)
            {
                Barriers.Add(evidence);
                CommitOrder.Add("E5");
            }

            return BarrierCloseRequest.HasValue ? BarrierAnswer.RequestClose(BarrierReadiness, BarrierCloseRequest.Value) : BarrierAnswer.Continue(BarrierReadiness);
        }

        public EvidenceReadiness CommitWaitArmed(WaitArmedEvidence evidence)
        {
            if (WaitArmedAnswer == EvidenceReadiness.Ready)
            {
                ArmedWaits.Add(evidence);
                CommitOrder.Add("E6a");
            }

            return WaitArmedAnswer;
        }

        public EvidenceReadiness CommitWaitResolved(WaitResolvedEvidence evidence)
        {
            if (WaitResolvedAnswer == EvidenceReadiness.Ready)
            {
                ResolvedWaits.Add(evidence);
                CommitOrder.Add("E6b");
            }

            return WaitResolvedAnswer;
        }

        public EvidenceReadiness CommitAssertionEvidence(AssertionEvidence evidence)
        {
            if (AssertionAnswer == EvidenceReadiness.Ready)
            {
                Assertions.Add(evidence);
                CommitOrder.Add("E8");
            }

            return AssertionAnswer;
        }
    }

    private sealed class RecordingObserver : IRecordingObserver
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

    private static RecordingOpenRequest Request() => new(new ReplayComparisonProfileRef(new ReplayComparisonProfileId("strict"), new ContractVersion(1, 0)), new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0)), "root", new RedactionPolicyId("default-redaction"));

    private static (KernelFixture Fixture, ScriptedRecordingCoordinator Coordinator) Build()
    {
        var coordinator = new ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(coordinator: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0)), ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        return (fixture, coordinator);
    }

    [Test]
    public void BindHappensOnceAtStartBeforeAnyCallback()
    {
        var (_, coordinator) = Build();
        Assert.That(coordinator.Bound, Is.Not.Null);
    }

    [Test]
    public void OpeningDrainsInFlightWorkBeforeE1()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();

        fixture.Submit("r-1");
        fixture.AdvanceUntilIdle();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.Submit("r-2");
        fixture.Advance();

        Assert.That(observer.Answers, Is.Empty, "the fence is draining, not done");
        Assert.That(coordinator.Opens, Is.Empty);

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected));
        Assert.That(coordinator.Opens, Has.Count.EqualTo(1));
        Assert.That(coordinator.Terminals[0].Request, Is.EqualTo(new RequestId("r-1")), "the pre-fence member drained to its terminal before E1");
        Assert.That(fixture.TraceKinds().FindAll(kind => kind == "Admitted"), Has.Count.EqualTo(2), "the held admission proceeded after the fence lifted");
        Assert.That(coordinator.Opens[0].BaseSnapshot.Snapshot.IsAddressed, Is.True);
        Assert.That(coordinator.Opens[0].Catalog.CompletionBindings.Length, Is.GreaterThan(0));
    }

    [Test]
    public void PendingOpenEvidenceRetriesAcrossAdvancesAndAnswersOnce()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        coordinator.OpenAnswer = EvidenceReadiness.Pending;
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.Advance();
        fixture.Advance();
        Assert.That(observer.Answers, Is.Empty);

        coordinator.OpenAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));
    }

    [Test]
    public void AnOrderlyCloseDrainsResolvesWaitsAndCommitsE7()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        var recording = fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        var waitObserver = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();

        fixture.Runtime.Recording.CloseRecording(recording, observer);
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.True);
        Assert.That(coordinator.Closes, Has.Count.EqualTo(1));
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled), "armed waits resolve as Cancelled before E7 (guarantees.md §5.9)");
    }

    [Test]
    public void ACloseRequestFromTheCoordinatorDrivesTheCloseFence()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        coordinator.CloseRequested = new OutcomeReason("SizeLimit");
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(observer.ClosedReason!.Value.IsFulld, Is.False);
        Assert.That(observer.ClosedReason.Value.Reason.Value, Is.EqualTo("SizeLimit"));
    }

    [Test]
    public void AnUnkeyedTargetIsRefusedWhileRecording()
    {
        var coordinator = new ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(coordinator: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0)), ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        var keyless = fixture.Runtime.Bootstrap.RegisterNode(new NodeRegistration(authorKey: null, NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(KernelFixture._invoke, initiallyAvailable: true) }), new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture._agentDomain, KernelFixture._recordDomain }))));
        fixture.Runtime.Start(fixture.Executor);

        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected));

        var submission = new RecordingObserverlessSubmit(fixture, keyless);
        Assert.That(submission.Rejected[0].Reason.Value, Is.EqualTo("UnkeyedTarget"));
    }

    private sealed class RecordingObserverlessSubmit
    {
        internal List<(RequestId Request, OutcomeReason Reason)> Rejected { get; }

        internal RecordingObserverlessSubmit(KernelFixture fixture, NodeRef keyless)
        {
            var observer = new RecordingObserver2();
            fixture.Runtime.Ingress.Submit(new IntentSubmission(new RequestId("r-keyless"), KernelFixture._invoke, TargetReference.ForNode(keyless), InvocationPayload.Empty, new IdentityEnvelope(KernelFixture._agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), observer));
            fixture.AdvanceUntilIdle();
            Rejected = observer.Rejected;
        }

        private sealed class RecordingObserver2 : ISubmissionObserver
        {
            internal List<(RequestId Request, OutcomeReason Reason)> Rejected { get; } = new();

            public void OnAccepted(RequestId request) { }

            public void OnRejected(RequestId request, OutcomeReason reason) => Rejected.Add((request, reason));
        }
    }

    [Test]
    public void OpenRefusalsAnswerHonestly()
    {
        var plain = new KernelFixture(codec: new TestDeterministicStateCodec());
        var observer = new RecordingObserver();
        plain.Runtime.Recording.OpenRecording(Request(), observer);
        plain.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected3));

        var codecless = new KernelFixture(coordinator: new ScriptedRecordingCoordinator());
        var observer2 = new RecordingObserver();
        codecless.Runtime.Recording.OpenRecording(Request(), observer2);
        codecless.AdvanceUntilIdle();
        Assert.That(observer2.Answers, Is.EqualTo(_expected4));

        var (fixture, _) = Build();
        var observer3 = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(new RecordingOpenRequest(Request().Profile, new ViewContractRef(new ViewContractId("nope"), new ContractVersion(1, 0)), "root", Request().RedactionPolicy), observer3);
        fixture.AdvanceUntilIdle();
        Assert.That(observer3.Answers, Is.EqualTo(_expected6));

        var observer4 = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer4);
        fixture.AdvanceUntilIdle();
        var observer5 = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer5);
        fixture.AdvanceUntilIdle();
        Assert.That(observer4.Answers, Is.EqualTo(_expected));
        Assert.That(observer5.Answers, Is.EqualTo(_expected7));
    }

    [Test]
    public void ExplicitNoRecordingSkipsAdmissionEvidenceCreation()
    {
        var schema = new ArgumentSchema(ImmutableArray.CreateRange(new[] { new ArgumentField("token", FieldType.String, required: true, Sensitivity.Sensitive) }));
        var payload = new InvocationPayload(ImmutableArray.CreateRange(new[] { new NamedField("token", FieldValue.Of("hunter2")) }));

        var plain = new KernelFixture(invokeSchema: schema);
        var observer = plain.Submit("r-1", payload: payload);
        plain.AdvanceUntilIdle();
        Assert.That(observer.Accepted, Has.Count.EqualTo(1));
        Assert.That(plain.Executor.Requests, Has.Count.EqualTo(1), "with the no-op recording implementation the admission proceeds without any evidence obligation");
        plain.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        plain.AdvanceUntilIdle();
        Assert.That(plain.Query("r-1"), Is.EqualTo(QueryAnswer.Terminal(InteractionOutcome.Succeeded)));

        var coordinator = new ScriptedCoordinator();
        var recorded = new KernelFixture(invokeSchema: schema, coordinator: coordinator);
        recorded.Submit("r-1", payload: payload);
        recorded.AdvanceUntilIdle();
        Assert.That(coordinator.Admissions, Has.Count.EqualTo(1), "the same submission creates admission evidence only when a real coordinator is bound");
        Assert.That(coordinator.Admissions[0].Arguments.Fields[0].IsSecret, Is.True, "the recorded argument projection exists only on the evidence path the no-op implementation skips");
    }

    [Test]
    public void EvidenceQueueDrainsBeforeTurnActionsThatCanAddCuts()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        coordinator.BarrierReadiness = EvidenceReadiness.Pending;
        fixture.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.Advance();

        fixture.Submit("r-1");
        fixture.Advance();
        fixture.Advance();
        Assert.That(coordinator.CommitOrder, Is.Empty, "the admission waits behind the queued barrier obligation");

        coordinator.BarrierReadiness = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder[0], Is.EqualTo("E5"), "the queued obligation commits before the admission cut it was ahead of");
        Assert.That(coordinator.CommitOrder[1], Is.EqualTo("E2"));

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();
    }

    [Test]
    public void CompletionE4MayOvertakeOnlyWhileTheHeadIsHeldByAScriptedPendingSink()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        fixture.Submit("r-1");
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expectedE2Only));

        coordinator.BarrierReadiness = EvidenceReadiness.Pending;
        fixture.Runtime.Ingress.ReportObservedExternal(new ObservedExternalReport("external-effect", null, null));
        fixture.Advance();
        Assert.That(coordinator.Barriers, Is.Empty, "the barrier head is held by the pending sink");

        fixture.Submit("r-2");
        fixture.Advance();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expectedE2Only), "a fresh admission does not overtake the held head");

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.Advance();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expectedE2ThenE4), "the completion E4 overtakes the held head");
        Assert.That(coordinator.Terminals, Has.Count.EqualTo(1));
        Assert.That(coordinator.Barriers, Is.Empty);

        coordinator.BarrierReadiness = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.CommitOrder, Is.EqualTo(_expectedOvertakeOrder));
        Assert.That(coordinator.Barriers[0].ContaminatedRequests[0], Is.EqualTo(new RequestId("r-1")), "contamination authority sits in the barrier's request list, not in stream order");
    }

    [Test]
    public void HeadOnlyRetryPreservesAdmissionOrder()
    {
        var coordinator = new ScriptedCoordinator { AdmissionAnswer = EvidenceReadiness.Pending };
        var fixture = new KernelFixture(coordinator: coordinator);
        fixture.Submit("r-1");
        fixture.Advance(maxTurns: 4);
        fixture.Submit("r-2");
        fixture.Advance(maxTurns: 4);
        fixture.Submit("r-3");
        fixture.Advance(maxTurns: 4);
        Assert.That(fixture.Executor.Requests, Is.Empty, "every admission waits behind the oldest stalled one");

        coordinator.AdmissionAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.Admissions, Has.Count.EqualTo(3));
        Assert.That(coordinator.Admissions[0].Request, Is.EqualTo(new RequestId("r-1")));
        Assert.That(coordinator.Admissions[1].Request, Is.EqualTo(new RequestId("r-2")));
        Assert.That(coordinator.Admissions[2].Request, Is.EqualTo(new RequestId("r-3")), "later stalls and new mailbox submissions never overtake the oldest");
    }

    [Test]
    public void WaitArmedDuringAFenceResolvesWithoutArtifactEvidence()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        var recording = fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        fixture.Submit("r-1");
        fixture.AdvanceUntilIdle();
        fixture.Runtime.Recording.CloseRecording(recording, observer);

        var waitObserver = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.Advance();

        fixture.Executor.CompleteLast(SideEffectResolution.Succeeded(new CompletionEvidence(KernelFixture._applied, CompletionEvidenceKind.Applied, default)));
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled), "the wait still resolves for its observer");
        Assert.That(coordinator.ArmedWaits, Is.Empty, "E6 engages the artifact only while Active");
        Assert.That(coordinator.ResolvedWaits, Is.Empty);
    }

    [Test]
    public void E7NeverCommitsOverAHeldCancellationE6b()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        var recording = fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        var waitObserver = new RecordingWaitObserver();
        fixture.Runtime.Control.ArmWait(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition, KernelFixture._agent, timeoutAtLogicalTime: long.MaxValue, waitObserver);
        fixture.AdvanceUntilIdle();

        coordinator.WaitResolvedAnswer = EvidenceReadiness.Pending;
        fixture.Runtime.Recording.CloseRecording(recording, observer);
        fixture.Advance();
        fixture.Advance();

        Assert.That(waitObserver.Resolutions[0].Resolution, Is.EqualTo(PredicateResolution.Cancelled));
        Assert.That(observer.Answers, Is.EqualTo(_expected), "E7 must not commit while the cancellation E6b is held by a Pending sink answer");
        Assert.That(coordinator.Closes, Is.Empty);

        coordinator.WaitResolvedAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Answers, Is.EqualTo(_expected2));
        Assert.That(coordinator.ResolvedWaits, Has.Count.EqualTo(1), "the fence rechecks on a later turn and the E6b lands before E7");
        Assert.That(coordinator.Closes, Has.Count.EqualTo(1));
    }

    [Test]
    public void PublicationStaysFrozenThroughTheCommittingPhase()
    {
        var (fixture, coordinator) = Build();
        var services = fixture.Runtime.RecordObservation;
        Assert.That(services.TryMaterializeView(Request().RecordView, "root", null, out var before, out _), Is.True);
        var frozenRevision = before!.Snapshot.Basis.Revision;

        coordinator.OpenAnswer = EvidenceReadiness.Pending;
        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.Advance();
        fixture.PublishInventory(7);
        fixture.Advance();
        Assert.That(observer.Answers, Is.Empty, "the open is still committing its E1");

        coordinator.OpenAnswer = EvidenceReadiness.Ready;
        fixture.AdvanceUntilIdle();

        Assert.That(observer.Answers, Is.EqualTo(_expected));
        Assert.That(coordinator.Opens[0].BaseSnapshot.Snapshot.Basis.Revision, Is.EqualTo(frozenRevision), "the basis pinned for E1 predates the publication, which stayed frozen through Committing");

        Assert.That(services.TryMaterializeView(Request().RecordView, "root", null, out var after, out _), Is.True);
        Assert.That(after!.Snapshot.Basis.Revision, Is.GreaterThan(frozenRevision), "once the fence lifts, the publication is visible");
    }

    [Test]
    public void TeardownNotifiesTheCoordinatorWhileStillAddressable()
    {
        var (fixture, coordinator) = Build();
        var observer = new RecordingObserver();
        fixture.Runtime.Recording.OpenRecording(Request(), observer);
        fixture.AdvanceUntilIdle();

        fixture.Runtime.Control.TearDownIncarnation();
        fixture.AdvanceUntilIdle();

        Assert.That(coordinator.TornDown, Is.True);
        Assert.That(coordinator.AddressableAtTeardown, Is.True, "the coordinator's Incomplete(IncarnationChanged) attempt needs live services");
        Assert.That(observer.Answers, Is.EqualTo(_expected5));
    }
}
