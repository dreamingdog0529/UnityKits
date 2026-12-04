using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

internal static class AssertEx
{
    internal static TException Throws<TException>(Action action)
        where TException : Exception => Assert.Throws<TException>(action)!;
}

internal sealed class MutableClock : IMonotonicClock
{
    internal long _value;

    public long Now => _value;
}

internal sealed class RecordingObserver : ISubmissionObserver
{
    internal List<OperationId> Accepted { get; } = new();

    internal List<(OperationId Operation, OutcomeReason Reason)> Rejected { get; } = new();

    public void OnAccepted(OperationId operationId) => Accepted.Add(operationId);

    public void OnRejected(OperationId operationId, OutcomeReason reason) => Rejected.Add((operationId, reason));
}

internal sealed class RecordingWaitObserver : IWaitObserver
{
    internal List<(OperationId Operation, PredicateResolution Resolution)> Resolutions { get; } = new();

    public void OnResolved(OperationId operation, PredicateResolution resolution) => Resolutions.Add((operation, resolution));
}

internal sealed class RecordingAssertionObserver : IAssertionObserver
{
    internal ImmutableArray<PredicateEvaluationResult>? Results { get; private set; }

    public void OnEvaluated(ImmutableArray<PredicateEvaluationResult> results) => Results = results;
}

internal sealed class TestDeterministicStateCodec : IDeterministicStateCodec
{
    public CanonicalStateResult Encode(ObservationSnapshot snapshot)
    {
        var text = new System.Text.StringBuilder();
        var basis = snapshot.Basis;
        text.Append(basis.InstanceId).Append('|').Append(basis.Revision).Append('|').Append(basis.ViewId).Append('@').Append(basis.ViewVersion).Append('|').Append(basis.Domain).Append('|').Append(basis.Scope).Append('\n');
        foreach (var node in snapshot.Nodes)
        {
            text.Append("n:").Append(node.Key).Append('|').Append(node.Role).Append('|').Append(node.Parent ?? "-").Append('|').Append(node.VisibleChildCount);
            foreach (var attribute in node.Attributes)
            {
                text.Append('|').Append(attribute.Name).Append('=').Append(attribute.Redacted ? "<redacted>" : attribute.Value.ToString());
            }

            foreach (var capability in node.Capabilities)
            {
                text.Append('|').Append(capability.Capability).Append(':').Append(capability.Available);
            }

            text.Append('\n');
        }

        foreach (var source in snapshot.Sources)
        {
            text.Append("s:").Append(source.Key).Append('|').Append(source.Omission?.ToString() ?? "-");
            foreach (var field in source.Fields)
            {
                text.Append('|').Append(field.Name).Append('=').Append(field.Value.ToString());
            }

            text.Append('\n');
        }

        text.Append("c:").Append(snapshot.Coverage.ToString());
        var payload = System.Text.Encoding.UTF8.GetBytes(text.ToString());

        var hash = 14695981039346656037UL;
        foreach (var b in payload)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }

        var digest = new byte[8];
        for (var i = 0; i < 8; i++)
        {
            digest[i] = (byte)(hash >> (8 * i));
        }

        return new CanonicalStateResult(Digest.From(digest, "fnv1a64"), payload);
    }
}

internal sealed class RecordingSnapshotObserver : ISnapshotObserver
{
    internal List<(OperationId Operation, PinnedSnapshot Snapshot)> Pinned { get; } = new();

    internal List<(OperationId Operation, string Reason)> Refused { get; } = new();

    public void OnPinned(OperationId operation, PinnedSnapshot snapshot) => Pinned.Add((operation, snapshot));

    public void OnRefused(OperationId operation, string reasonCode) => Refused.Add((operation, reasonCode));
}

internal sealed class ScriptedExecutor : ISideEffectExecutor
{
    internal enum Mode
    {
        Capture,
        Refuse,
        Throw,
    }

    private ISideEffectCompletionSink? _sink;

    internal Mode Behavior { get; set; } = Mode.Capture;

    internal OutcomeReason RefusalCode { get; set; } = new("TargetGone");

    internal List<SideEffectRequest> Requests { get; } = new();

    internal List<OperationId> CancelRequests { get; } = new();

    internal Action<SideEffectRequest>? OnExecute { get; set; }

    internal ISideEffectCompletionSink Sink => _sink ?? throw new InvalidOperationException("Not attached.");

    public void Attach(ISideEffectCompletionSink completionSink) => _sink = completionSink;

    public void Detach() => _sink = null;

    public SideEffectResolution Execute(SideEffectRequest request)
    {
        Requests.Add(request);
        OnExecute?.Invoke(request);
        return Behavior switch
        {
            Mode.Refuse => SideEffectResolution.Rejected(RefusalCode),
            Mode.Throw => throw new InvalidOperationException("executor exploded"),
            _ => SideEffectResolution.Accepted(),
        };
    }

    public void RequestCancel(OperationId operationId) => CancelRequests.Add(operationId);

    internal void CompleteLast(SideEffectResolution resolution, ImmutableArray<ContinuationRequest>? continuations = null)
    {
        Sink.ReportCompletion(new SideEffectCompletion(Requests[^1].OperationId, resolution, continuations));
    }

    internal void FenceLast()
    {
        Sink.ReportFenceReached(Requests[^1].OperationId);
    }
}

internal sealed class KernelFixture
{
    internal const string AgentDomain = "agent-domain";
    internal const string HumanDomain = "human-domain";
    internal const string RecordDomain = "record-domain";

    internal static readonly Principal _agent = new(Principal.WellKnownKinds.AgentSession, "agent-1");
    internal static readonly Principal _human = new(Principal.WellKnownKinds.LocalUser, "user-1");

    internal static readonly CapabilityId _invoke = new("Invoke");

    internal const string AppliedProfile = "Applied";

    internal static readonly RecordedPredicateDescriptor _labelExists = new("labelExists");

    internal static PredicateDefinition LabelExistsDefinition => new PredicateDefinition(ImmutableArray.CreateRange(new[] { new PredicateClause(new ClauseId("c0"), new ComparisonExpression(new FieldPath("nodes/save/attributes/label"), ComparisonOperator.Eq, PredicateOperand.Of("Saved"))) }));

    internal MutableClock Clock { get; } = new();

    internal ScriptedExecutor Executor { get; } = new();

    internal SignalRouterKernel Kernel { get; }

    internal NodeId SaveNode { get; }

    internal long LogicalNow { get; set; } = 100;

    internal KernelFixture(int mutationCapacity = 256, int pendingCapacity = 4096, int terminalCapacity = 4096, long terminalRetention = 300, int traceCapacity = 8192, int perSourcePending = 16, PredicateDefinition? invokePrecondition = null, PredicateDefinition? invokePostcondition = null, ArgumentSchema? invokeSchema = null, string? invokeProfile = null, ISessionRecorder? recorder = null, int observationBudgetBytes = 256 * 1024, int observationBudgetNodes = 2048, int maxPinnedSnapshots = 32, int maxObservationFieldBytes = 4096, IDeterministicStateCodec? codec = null, ILogger? logger = null, int stateStoreMaxBlobBytes = 1024 * 1024, long stateStoreMaxTotalBytes = 64L * 1024 * 1024, int timelineRetentionEntries = 128, long timelineRetentionBytes = 8L * 1024 * 1024, bool start = true)
    {
        var options = new SignalRouterOptions
        {
            Clock = Clock,
            InstanceId = "incarnation-1",
            StateCodec = codec,
            Recorder = recorder ?? NullSessionRecorder.Instance,
            Security = new SecurityOptions(
                defaultRecordDomain: RecordDomain,
                principalDomains: new Dictionary<string, string>
                {
                    [Principal.WellKnownKinds.AgentSession] = AgentDomain,
                    [Principal.WellKnownKinds.LocalUser] = HumanDomain,
                    [Principal.WellKnownKinds.TestHarness] = RecordDomain,
                },
                defaultPrincipalDomain: AgentDomain
            ),
            Redaction = new RedactionOptions(new byte[] { 1, 2, 3, 4 }),
            Logger = logger ?? NullLogger<SignalRouterKernel>.Instance,
            Limits = new KernelLimits(mailboxMutationCapacity: mutationCapacity, sourcePublicationPendingPerSource: perSourcePending, recoveryIndexPendingCapacity: pendingCapacity, recoveryIndexTerminalCapacity: terminalCapacity, recoveryIndexTerminalRetentionLogicalTime: terminalRetention, traceRingCapacity: traceCapacity, observationBudgetBytes: observationBudgetBytes, observationBudgetNodes: observationBudgetNodes, maxPinnedSnapshots: maxPinnedSnapshots, maxObservationFieldBytes: maxObservationFieldBytes, stateStoreMaxBlobBytes: stateStoreMaxBlobBytes, stateStoreMaxTotalBytes: stateStoreMaxTotalBytes, timelineRetentionEntries: timelineRetentionEntries, timelineRetentionBytes: timelineRetentionBytes),
        };
        Kernel = new SignalRouterKernel(options);

        var visibleToAll = new ExposurePolicy(ImmutableArray.CreateRange(new[] { AgentDomain, HumanDomain, RecordDomain }));

        Kernel.Registry.RegisterCapability(new CapabilityDescriptor(_invoke, invokeSchema ?? ArgumentSchema.Empty, invokePrecondition, invokeProfile ?? AppliedProfile, invokePostcondition));

        SaveNode = Kernel.Registry.RegisterNode(new NodeRegistration("save", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), visibleToAll));

        Kernel.Registry.RegisterNode(new NodeRegistration("secret", NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(_invoke, initiallyAvailable: true) }), ExposurePolicy.Hidden));

        Kernel.Registry.RegisterStateSource(new StateSourceRegistration("inventory", new StateSourceContractDescriptor("inventory", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard), new SourceFieldSchema("secret", FieldType.String, Sensitivity.Sensitive) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound));

        if (start)
        {
            Kernel.Start(Executor);
        }
    }

    internal RecordingObserver Submit(string operation, string targetKey = "save", Principal? principal = null, Provenance provenance = Provenance.Automation, InvocationPayload? payload = null)
    {
        var observer = new RecordingObserver();
        Kernel.Submit(new InvocationRequest(_invoke, TargetReference.ForKey(targetKey), payload ?? InvocationPayload.Empty, new InvocationContext(principal ?? _agent, InvocationContext.DefaultOrigin, provenance, Causality.Root()), new OperationId(operation), observer));
        return observer;
    }

    internal AdvanceReport Advance(int maxTurns = 64)
    {
        return Kernel.Advance(new AdvanceBudget(maxTurns, deadline: long.MaxValue, new LogicalTime(LogicalNow), FramePhase.Update));
    }

    internal void AdvanceUntilIdle(int maxAdvances = 16)
    {
        for (var i = 0; i < maxAdvances; i++)
        {
            var report = Advance();
            if (!report.WorkRemaining)
            {
                return;
            }
        }

        throw new InvalidOperationException("The kernel did not become idle.");
    }

    internal QueryAnswer Query(string operation, Principal? principal = null) => Kernel.GetOperation(new OperationId(operation), principal ?? _agent);

    internal List<string> TraceKinds()
    {
        var kinds = new List<string>();
        foreach (var semanticEvent in Kernel.Diagnostics.Trace.Snapshot())
        {
            kinds.Add(semanticEvent.Kind.Value + (semanticEvent.DetailCode == null ? "" : ":" + semanticEvent.DetailCode));
        }

        return kinds;
    }

    internal void PublishInventory(long count, EventCausation? causation = null)
    {
        var answer = Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(count)) })), causation ?? EventCausation.None));
        Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
    }
}
