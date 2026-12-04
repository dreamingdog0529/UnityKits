using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Benchmarks;

public sealed class BenchWorld
{
    public const string AgentDomain = "agent-domain";
    public const string RecordDomain = "record-domain";

    public static readonly Principal Agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");

    public static readonly CapabilityId Invoke = new("Invoke");

    public const string Applied = "Applied";

    public const string AgentView = "agent-standard";

    public const string NeverSatisfied = "neverSatisfied";

    private static PredicateDefinition NeverSatisfiedDefinition() => new(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/node-00000/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("never"))) }));

    private sealed class RefusingExecutor : ISideEffectExecutor
    {
        public void Attach(ISideEffectCompletionSink completionSink) { }

        public void Detach() { }

        public SideEffectResolution Execute(SideEffectRequest request) => SideEffectResolution.Rejected(new OutcomeReason("BenchRefusal"));

        public void RequestCancel(OperationId operationId) { }
    }

    private sealed class NullSubmissionObserver : ISubmissionObserver
    {
        public static readonly NullSubmissionObserver Instance = new();

        public void OnAccepted(OperationId operationId) { }

        public void OnRejected(OperationId operationId, OutcomeReason reason) { }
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

    public SignalRouterKernel Kernel { get; }

    private BenchWorld(SignalRouterKernel kernel)
    {
        Kernel = kernel;
    }

    public static BenchWorld Create(int nodeCount, bool withCodec)
    {
        var options = new SignalRouterOptions
        {
            Clock = new ManualClock(),
            InstanceId = "bench-incarnation",
            StateCodec = withCodec ? new DeterministicStateCodec() : null,
            Security = new SecurityOptions(
                defaultRecordDomain: RecordDomain,
                principalDomains: new Dictionary<string, string>
                {
                    [Principal.WellKnownKinds.AgentSession] = AgentDomain,
                    [Principal.WellKnownKinds.TestHarness] = RecordDomain,
                },
                defaultPrincipalDomain: AgentDomain
            ),
            Redaction = new RedactionOptions(new byte[] { 1, 2, 3, 4 }),
            Logger = NullLogger<SignalRouterKernel>.Instance,
            Limits = new KernelLimits(observationBudgetBytes: 8 * 1024 * 1024, observationBudgetNodes: 4096, maxMaterializationNodes: 4096, maxMaterializationBytes: 8 * 1024 * 1024),
        };
        var kernel = new SignalRouterKernel(options);

        kernel.Registry.RegisterCapability(new CapabilityDescriptor(Invoke, ArgumentSchema.Empty, precondition: null, Applied, postcondition: null));

        var visible = new ExposurePolicy(ImmutableArray.CreateRange(new[] { AgentDomain, RecordDomain }));
        for (var i = 0; i < nodeCount; i++)
        {
            var ordinal = i.ToString("D5", CultureInfo.InvariantCulture);
            kernel.Registry.RegisterNode(new NodeRegistration("node-" + ordinal, NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Label " + ordinal), Sensitivity.Standard), new NodeAttribute("value", FieldValue.Of((long)i), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(Invoke, initiallyAvailable: true) }), visible));
        }

        kernel.Registry.RegisterStateSource(new StateSourceRegistration("inventory", new StateSourceContractDescriptor("inventory", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

        kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 4096, maxFieldBytes: 4096, includeKeylessNodes: false));

        kernel.Start(new RefusingExecutor());
        var world = new BenchWorld(kernel);

        world.PublishInventory(0);
        world.AdvanceUntilIdle();
        return world;
    }

    public AdvanceReport Advance() => Kernel.Advance(new AdvanceBudget(maxTurns: 64, deadline: long.MaxValue, new LogicalTime(100), FramePhase.Update));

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
        Kernel.Submit(new InvocationRequest(Invoke, TargetReference.ForKey("node-00000"), InvocationPayload.Empty, new InvocationContext(Agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId("req-" + _requestSequence.ToString(CultureInfo.InvariantCulture)), NullSubmissionObserver.Instance));
    }

    public void FillTerminals(int count)
    {
        for (var i = 0; i < count; i++)
        {
            SubmitOne();
            AdvanceUntilIdle();
        }
    }

    public OperationId RequestSnapshot() => Kernel.RequestSnapshot(AgentView, Agent, "root", NullSnapshotObserver.Instance);

    public void ReleaseSnapshot(OperationId operation) => Kernel.ReleaseSnapshot(operation);

    public void VerifySnapshotSucceeds(int expectedNodes)
    {
        var observer = new CountingSnapshotObserver();
        var operation = Kernel.RequestSnapshot(AgentView, Agent, "root", observer);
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

        if (snapshot.Snapshot.Nodes.Length != expectedNodes)
        {
            throw new InvalidOperationException($"Expected {expectedNodes} observed nodes, got {snapshot.Snapshot.Nodes.Length}.");
        }

        ReleaseSnapshot(operation);
        AdvanceUntilIdle();
    }

    public void ArmWaits(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Kernel.ArmWait(NeverSatisfied, NeverSatisfiedDefinition(), Agent, timeoutAtLogicalTime: long.MaxValue, NullWaitObserver.Instance);
        }

        AdvanceUntilIdle();
    }

    public void PublishInventory(long count)
    {
        var answer = Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), EventCausation.None));
        if (answer != PublicationAnswer.Accepted)
        {
            throw new InvalidOperationException("Publication refused: " + answer);
        }
    }
}
