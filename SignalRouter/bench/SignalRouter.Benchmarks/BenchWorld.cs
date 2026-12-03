using System;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Benchmarks;

public sealed class BenchWorld
{
    public static readonly SecurityDomainId AgentDomain = new("agent-domain");
    public static readonly SecurityDomainId RecordDomain = new("record-domain");

    public static readonly Principal Agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");

    public static readonly CapabilityRef Invoke = new(new CapabilityId("Invoke"), new ContractVersion(1, 0));

    public static readonly CompletionProfileRef Applied = new(new CompletionProfileId("Applied"), new ContractVersion(1, 0));

    public static readonly ViewContractRef AgentView = new(new ViewContractId("agent-standard"), new ContractVersion(1, 0));

    public static readonly RecordedPredicateRef NeverSatisfied = new(new RecordedPredicateId("neverSatisfied"), new ContractVersion(1, 0));

    private static PredicateDefinition NeverSatisfiedDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/node-00000/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("never"))) }));

    private sealed class FixedClock : IMonotonicClock
    {
        public long Now => 0;
    }

    private sealed class RefusingExecutor : IExternalSideEffectExecutor
    {
        public void Attach(ISideEffectCompletionSink completionSink) { }

        public void Detach() { }

        public SideEffectAdoption Execute(SideEffectRequest request) => SideEffectAdoption.Refused(new OutcomeReason("BenchRefusal"));

        public void RequestCancel(SideEffectPermitToken permit) { }
    }

    private sealed class NullSubmissionObserver : ISubmissionObserver
    {
        public static readonly NullSubmissionObserver Instance = new();

        public void OnAccepted(RequestId request) { }

        public void OnRejected(RequestId request, OutcomeReason reason) { }
    }

    private sealed class NullSnapshotObserver : ISnapshotObserver
    {
        public static readonly NullSnapshotObserver Instance = new();

        public void OnPinned(OperationId operation, PinnedSnapshot snapshot) { }

        public void OnRefused(OperationId operation, string reasonCode) { }
    }

    private sealed class CountingSnapshotObserver : ISnapshotObserver
    {
        public int PinnedCount;

        public PinnedSnapshot? Last;

        public void OnPinned(OperationId operation, PinnedSnapshot snapshot)
        {
            PinnedCount++;
            Last = snapshot;
        }

        public void OnRefused(OperationId operation, string reasonCode) => throw new InvalidOperationException("Snapshot refused: " + reasonCode);
    }

    private sealed class NullWaitObserver : IWaitObserver
    {
        public static readonly NullWaitObserver Instance = new();

        public void OnResolved(OperationId operation, PredicateResolution resolution) { }
    }

    private int _requestSequence;

    public KernelRuntime Runtime { get; }

    private BenchWorld(KernelRuntime runtime)
    {
        Runtime = runtime;
    }

    public static BenchWorld Create(int nodeCount, bool withCodec)
    {
        var options = new KernelOptions(new FixedClock(), new byte[] { 1, 2, 3, 4 }, ImmutableArray.CreateRange(new[] { new PrincipalDomainBinding(Principal.WellKnownKinds.AgentSession, AgentDomain), new PrincipalDomainBinding(Principal.WellKnownKinds.TestHarness, RecordDomain) }), RecordDomain, deterministicStateCodec: withCodec ? new DeterministicStateCodec() : null, limits: new KernelLimits(observationBudgetBytes: 8 * 1024 * 1024, observationBudgetNodes: 4096, maxMaterializationNodes: 4096, maxMaterializationBytes: 8 * 1024 * 1024));
        var runtime = new KernelRuntime(new RuntimeIncarnationId("bench-incarnation"), options, NullLogger<KernelRuntime>.Instance);

        runtime.Bootstrap.RegisterCapability(new CapabilityDescriptor(Invoke, ArgumentSchema.Empty, precondition: null, Applied, postcondition: null));

        var visible = new ExposurePolicy(ImmutableArray.CreateRange(new[] { AgentDomain, RecordDomain }));
        for (var i = 0; i < nodeCount; i++)
        {
            var ordinal = i.ToString("D5", CultureInfo.InvariantCulture);
            runtime.Bootstrap.RegisterNode(new NodeRegistration(new AuthorKey("node-" + ordinal), NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Label " + ordinal), Sensitivity.Standard), new NodeAttribute("value", FieldValue.Of((long)i), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(Invoke, initiallyAvailable: true) }), visible));
        }

        runtime.Bootstrap.RegisterStateSource(new StateSourceRegistration(new StateSourceKey("inventory"), new StateSourceContractDescriptor(new StateSourceContractRef(new StateSourceContractId("inventory"), new ContractVersion(1, 0)), ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

        runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 4096, maxFieldBytes: 4096, includeKeylessNodes: false));

        runtime.Start(new RefusingExecutor());
        var world = new BenchWorld(runtime);

        world.PublishInventory(0);
        world.AdvanceUntilIdle();
        return world;
    }

    public AdvanceReport Advance() => Runtime.Advance(new AdvanceBudget(maxTurns: 64, deadline: long.MaxValue, new LogicalTime(100), FramePhase.Update));

    public void AdvanceUntilIdle(int maxAdvances = 256)
    {
        for (var i = 0; i < maxAdvances; i++)
        {
            if (!Advance().WorkRemaining)
            {
                return;
            }
        }

        throw new InvalidOperationException("The kernel did not become idle.");
    }

    public void SubmitOne()
    {
        _requestSequence++;
        Runtime.Ingress.Submit(new IntentSubmission(new RequestId("req-" + _requestSequence.ToString(CultureInfo.InvariantCulture)), Invoke, TargetReference.ForKey(new AuthorKey("node-00000")), InvocationPayload.Empty, new IdentityEnvelope(Agent, IngressPath.InProcessApi, Provenance.Automation, Causality.Root()), NullSubmissionObserver.Instance));
    }

    public void FillTerminals(int count)
    {
        for (var i = 0; i < count; i++)
        {
            SubmitOne();
            AdvanceUntilIdle();
        }
    }

    public OperationId RequestSnapshot() => Runtime.Control.RequestSnapshot(AgentView, Agent, "root", NullSnapshotObserver.Instance);

    public void ReleaseSnapshot(OperationId operation) => Runtime.Control.ReleaseSnapshot(operation);

    public void VerifySnapshotSucceeds(int expectedNodes)
    {
        var observer = new CountingSnapshotObserver();
        var operation = Runtime.Control.RequestSnapshot(AgentView, Agent, "root", observer);
        AdvanceUntilIdle();
        if (observer.PinnedCount != 1)
        {
            throw new InvalidOperationException("Expected exactly one pinned snapshot.");
        }

        var snapshot = observer.Last!;
        if (!snapshot.Snapshot.Coverage.IsFull)
        {
            throw new InvalidOperationException("The verification snapshot is incomplete; the bench world must materialize fully.");
        }

        if (snapshot.Materialization.Nodes.Length != expectedNodes)
        {
            throw new InvalidOperationException($"Expected {expectedNodes} materialized nodes, got {snapshot.Materialization.Nodes.Length}.");
        }

        ReleaseSnapshot(operation);
        AdvanceUntilIdle();
    }

    public void ArmWaits(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Runtime.Control.ArmWait(NeverSatisfied, NeverSatisfiedDefinition(), Agent, timeoutAtLogicalTime: long.MaxValue, NullWaitObserver.Instance);
        }

        AdvanceUntilIdle();
    }

    public void PublishInventory(long count)
    {
        var answer = Runtime.Ingress.PublishSourceDocument(new SourcePublication(new StateSourceKey("inventory"), new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), EventCausation.None));
        if (answer != PublicationAnswer.Accepted)
        {
            throw new InvalidOperationException("Publication refused: " + answer);
        }
    }
}
