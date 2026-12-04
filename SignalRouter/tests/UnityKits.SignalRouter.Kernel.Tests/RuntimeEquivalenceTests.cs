using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Adapters;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

public sealed class RuntimeEquivalenceTests
{
    private const string AgentView = "agent-standard";

    private sealed class RecordingRegistrationObserver : IRegistrationObserver
    {
        internal List<RegistrationReceipt> Receipts { get; } = new();

        public void OnCompleted(RegistrationReceipt receipt) => Receipts.Add(receipt);
    }

    private sealed class World
    {
        internal MutableClock Clock { get; } = new();

        internal ScriptedExecutor Executor { get; } = new();

        internal SignalRouterKernel Kernel { get; }

        private long _logicalNow = 100;

        private readonly ExposurePolicy _visibleToAll = new(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain, KernelFixture.HumanDomain, KernelFixture.RecordDomain }));

        internal World(bool reversedBootstrap, bool churn)
        {
            var options = new SignalRouterOptions
            {
                Clock = Clock,
                InstanceId = "incarnation-1",
                // TestDeterministicStateCodecではなく本物のコーデックを使う。FNVのテスト用ダブルはリビジョンをペイロードに描いてしまうので、ここで固定したい性質がずれてしまうため
                StateCodec = new DeterministicStateCodec(),
                Security = new SecurityOptions(
                    defaultRecordDomain: KernelFixture.RecordDomain,
                    principalDomains: new Dictionary<string, string>
                    {
                        [Principal.WellKnownKinds.AgentSession] = KernelFixture.AgentDomain,
                        [Principal.WellKnownKinds.LocalUser] = KernelFixture.HumanDomain,
                        [Principal.WellKnownKinds.TestHarness] = KernelFixture.RecordDomain,
                    },
                    defaultPrincipalDomain: KernelFixture.AgentDomain
                ),
                Redaction = new RedactionOptions(new byte[] { 1, 2, 3, 4 }),
                Logger = NullLogger<SignalRouterKernel>.Instance,
            };
            Kernel = new SignalRouterKernel(options);

            Kernel.Registry.RegisterCapability(new CapabilityDescriptor(KernelFixture._invoke, ArgumentSchema.Empty, precondition: null, KernelFixture.AppliedProfile, postcondition: null));

            var steps = new Action[] { () => Kernel.Registry.RegisterNode(new NodeRegistration("save", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Save"), Sensitivity.Standard) }), ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(KernelFixture._invoke, initiallyAvailable: true) }), _visibleToAll)), () => Kernel.Registry.RegisterNode(new NodeRegistration("secret", NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray.CreateRange(new[] { new CapabilityDeclaration(KernelFixture._invoke, initiallyAvailable: true) }), ExposurePolicy.Hidden)), () => Kernel.Registry.RegisterStateSource(new StateSourceRegistration("inventory", new StateSourceContractDescriptor("inventory", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("count", FieldType.Integer, Sensitivity.Standard), new SourceFieldSchema("secret", FieldType.String, Sensitivity.Sensitive) }), agentVisible: true, recordVisible: true, maxDocumentBytes: 4096), StateSourceClass.RevisionBound)), () => Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false)) };
            if (reversedBootstrap)
            {
                Array.Reverse(steps);
            }

            foreach (var step in steps)
            {
                step();
            }

            Kernel.Start(Executor);

            if (churn)
            {
                var observer = new RecordingRegistrationObserver();
                for (var i = 0; i < 3; i++)
                {
                    Kernel.Registry.RegisterNode(new NodeRegistration("churn-" + i, NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, _visibleToAll), observer);
                }

                AdvanceUntilIdle();
                Assert.That(observer.Receipts.Count, Is.EqualTo(3));
                foreach (var receipt in observer.Receipts)
                {
                    Assert.That(receipt.Succeeded, Is.True);
                    Kernel.Registry.UnregisterNode(receipt.Node!.Value, null);
                }

                AdvanceUntilIdle();
            }

            var lateObserver = new RecordingRegistrationObserver();
            Kernel.Registry.RegisterNode(new NodeRegistration("late", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new NodeAttribute("marker", FieldValue.Of("fresh"), Sensitivity.Standard) }), ImmutableArray<CapabilityDeclaration>.Empty, _visibleToAll), lateObserver);
            AdvanceUntilIdle();
            Assert.That(lateObserver.Receipts.Single().Succeeded, Is.True);
        }

        internal void AdvanceUntilIdle(int maxAdvances = 16)
        {
            for (var i = 0; i < maxAdvances; i++)
            {
                var report = Kernel.Advance(new AdvanceBudget(maxTurns: 64, deadline: long.MaxValue, new LogicalTime(_logicalNow), FramePhase.Update));
                if (!report.WorkRemaining)
                {
                    return;
                }
            }

            throw new InvalidOperationException("The kernel did not become idle.");
        }

        internal void RunStandardEpisode()
        {
            var answer = Kernel.PublishSourceDocument(new SourcePublication("inventory", new SourceDocument(ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(3L)) })), EventCausation.None));
            Assert.That(answer, Is.EqualTo(PublicationAnswer.Accepted));
            AdvanceUntilIdle();

            Executor.Behavior = ScriptedExecutor.Mode.Refuse;
            Kernel.Submit(new InvocationRequest(KernelFixture._invoke, TargetReference.ForKey("save"), InvocationPayload.Empty, new InvocationContext(KernelFixture._agent, InvocationContext.DefaultOrigin, Provenance.Automation, Causality.Root()), new OperationId("r1"), new RecordingObserver()));
            AdvanceUntilIdle();
        }

        internal PinnedSnapshot Pin()
        {
            var observer = new RecordingSnapshotObserver();
            Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", observer);
            AdvanceUntilIdle();
            Assert.That(observer.Refused, Is.Empty, "expected a pinned answer");
            return observer.Pinned.Single().Snapshot;
        }

        internal List<string> TraceRendering()
        {
            var events = new List<string>();
            foreach (var semanticEvent in Kernel.Diagnostics.Trace.Snapshot())
            {
                events.Add(string.Join("|", semanticEvent.Kind.Value, semanticEvent.InstanceId, semanticEvent.Causation.ToString(), semanticEvent.Operation?.Value ?? "-", semanticEvent.LogicalOrder?.ToString(CultureInfo.InvariantCulture) ?? "-", semanticEvent.Revision?.ToString(CultureInfo.InvariantCulture) ?? "-", semanticEvent.DetailCode ?? "-"));
            }

            return events;
        }
    }

    [Test]
    public void BootstrapOrderNeverLeaksIntoPortableOutput()
    {
        var forward = new World(reversedBootstrap: false, churn: false);
        var reversed = new World(reversedBootstrap: true, churn: false);
        forward.RunStandardEpisode();
        reversed.RunStandardEpisode();

        Assert.That(reversed.Kernel.GetOperation(new OperationId("r1"), KernelFixture._agent), Is.EqualTo(forward.Kernel.GetOperation(new OperationId("r1"), KernelFixture._agent)), "query answers are portable");
        Assert.That(reversed.TraceRendering(), Is.EqualTo(forward.TraceRendering()), "the full trace event sequence is portable");

        var forwardPin = forward.Pin();
        var reversedPin = reversed.Pin();
        Assert.That(forwardPin.Snapshot.IsAddressed, Is.True);
        Assert.That(reversedPin.Snapshot.ContentDigest, Is.EqualTo(forwardPin.Snapshot.ContentDigest), "the snapshot ContentDigest is a function of visible state, not registration order");
        Assert.That(reversedPin.Snapshot.Nodes.Select(node => node.Key).ToArray(), Is.EqualTo(forwardPin.Snapshot.Nodes.Select(node => node.Key).ToArray()));
    }

    [Test]
    public void HandleChurnAndSlotReuseNeverLeakIntoPortableOutput()
    {
        var pristine = new World(reversedBootstrap: false, churn: false);
        var churned = new World(reversedBootstrap: false, churn: true);
        pristine.RunStandardEpisode();
        churned.RunStandardEpisode();

        Assert.That(churned.Kernel.GetOperation(new OperationId("r1"), KernelFixture._agent), Is.EqualTo(pristine.Kernel.GetOperation(new OperationId("r1"), KernelFixture._agent)));

        var pristinePin = pristine.Pin();
        var churnedPin = churned.Pin();
        Assert.That(churnedPin.Snapshot.ContentDigest, Is.EqualTo(pristinePin.Snapshot.ContentDigest), "unregistered churn nodes leave no residue in the snapshot");
        Assert.That(churnedPin.Lookup.Lookup(new FieldPath("nodes/save/attributes/label")), Is.EqualTo(FieldLookup.Present(FieldValue.Of("Save"))));
        Assert.That(churnedPin.Lookup.Lookup(new FieldPath("nodes/churn-0/attributes/label")), Is.EqualTo(FieldLookup.OutOfScope), "an unregistered node answers exactly like one that never existed");
        Assert.That(churnedPin.Lookup.Lookup(new FieldPath("nodes/late/attributes/marker")), Is.EqualTo(FieldLookup.Present(FieldValue.Of("fresh"))), "the node in the recycled slot serves its own record, not a stale one");
    }

    [Test]
    public void RepeatedReadsAtOneRevisionAreIdentical()
    {
        var world = new World(reversedBootstrap: false, churn: false);
        world.RunStandardEpisode();

        var first = world.Pin();
        var second = world.Pin();
        Assert.That(second.Snapshot.ContentDigest, Is.EqualTo(first.Snapshot.ContentDigest), "materialization at one revision is deterministic");
        Assert.That(second.Snapshot.Basis.Revision, Is.EqualTo(first.Snapshot.Basis.Revision));
        foreach (var path in new[] { "nodes/save/attributes/label", "nodes/save", "sources/inventory/count", "nodes/secret/attributes/label" })
        {
            Assert.That(second.Lookup.Lookup(new FieldPath(path)), Is.EqualTo(first.Lookup.Lookup(new FieldPath(path))), $"lookup at '{path}' must answer identically at one revision");
        }
    }

    private sealed class RecordingLifecycleObserver : IRecordingObserver
    {
        internal List<string> Answers { get; } = new();

        public void OnOpened(OperationId recording) => Answers.Add("Opened");

        public void OnOpenRefused(OperationId recording, string reasonCode) => Answers.Add("OpenRefused:" + reasonCode);

        public void OnClosed(OperationId recording, RecordingCloseReason reason) => Answers.Add("Closed");

        public void OnFailed(OperationId recording, string reasonCode) => Answers.Add("Failed:" + reasonCode);
    }

    [Test]
    public void SourceTableVersionStaysFixedForTheIncarnation()
    {
        var coordinator = new RecordingStateMachineTests.ScriptedRecordingCoordinator();
        var fixture = new KernelFixture(recorder: coordinator, codec: new TestDeterministicStateCodec(), start: false);
        const string recordView = "record-standard";
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingLifecycleObserver();
        fixture.Kernel.Recording.Start(new RecordingOpenRequest("strict", recordView, "root", "default-redaction", ImmutableArray.CreateRange(new[] { KernelFixture._labelExists })), observer);
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Opens, Has.Count.EqualTo(1));
        var catalogVersion = coordinator.Opens[0].Catalog.StateSourceTableVersion;

        var assertions = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition) }), KernelFixture._agent, assertions));
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Assertions, Has.Count.EqualTo(1));
        Assert.That(coordinator.Assertions[0].StateSourceTableVersion, Is.EqualTo(catalogVersion), "the E8 cut agrees with the SnapshotCatalog captured at E1");

        var registration = new RecordingRegistrationObserver();
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("late-node", NodeRole.Button, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain, KernelFixture.RecordDomain }))), registration);
        fixture.AdvanceUntilIdle();
        Assert.That(registration.Receipts.Single().Succeeded, Is.True);
        fixture.PublishInventory(4);
        fixture.AdvanceUntilIdle();

        var assertionsAfterChurn = new RecordingAssertionObserver();
        fixture.Kernel.EvaluateAssertions(new AssertionBatch(ImmutableArray.CreateRange(new[] { new PredicateAssertion(KernelFixture._labelExists, KernelFixture.LabelExistsDefinition) }), KernelFixture._agent, assertionsAfterChurn));
        fixture.AdvanceUntilIdle();
        Assert.That(coordinator.Assertions, Has.Count.EqualTo(2));
        Assert.That(coordinator.Assertions[1].StateSourceTableVersion, Is.EqualTo(catalogVersion), "registration happens only at bootstrap, so runtime churn never moves the table version for this incarnation");
    }

    [Test]
    public void AHiddenNodeAnswersExactlyLikeAnUnregisteredOne()
    {
        var world = new World(reversedBootstrap: false, churn: false);
        world.RunStandardEpisode();
        var pin = world.Pin();

        var hidden = pin.Lookup.Lookup(new FieldPath("nodes/secret/attributes/label"));
        var unregistered = pin.Lookup.Lookup(new FieldPath("nodes/never-existed/attributes/label"));
        Assert.That(hidden, Is.EqualTo(unregistered));
        Assert.That(hidden, Is.EqualTo(FieldLookup.OutOfScope));

        var hiddenCount = pin.Lookup.CountCollection(new FieldPath("nodes/secret"));
        var unregisteredCount = pin.Lookup.CountCollection(new FieldPath("nodes/never-existed"));
        Assert.That(hiddenCount, Is.EqualTo(unregisteredCount));
    }
}
