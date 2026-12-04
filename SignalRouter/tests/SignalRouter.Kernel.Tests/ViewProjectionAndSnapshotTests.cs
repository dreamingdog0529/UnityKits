using System.Collections.Immutable;
using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Tests;

public sealed class ViewProjectionAndSnapshotTests
{
    private static readonly string[] _expected3 = new[] { "inside" };
    private static readonly string[] _expected2 = new[] { "secret" };
    private static readonly string[] _expected = new[] { "inside", "panel" };
    private const string AgentView = "agent-standard";

    private const string RecordView = "record-standard";

    private static KernelFixture BuildWithViews(int maxPinnedSnapshots = 32, string agentScope = "root")
    {
        var fixture = new KernelFixture(maxPinnedSnapshots: maxPinnedSnapshots, start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, agentScope, maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        return fixture;
    }

    private static PinnedSnapshot Pin(KernelFixture fixture, string view, Principal principal, string scope = "root")
    {
        var observer = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(view, principal, scope, observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Refused, Is.Empty, "expected a pinned answer");
        return observer.Pinned.Single().Snapshot;
    }

    [Test]
    public void AnAgentSnapshotProjectsTheComparisonSurfacePostVisibility()
    {
        var fixture = BuildWithViews();
        fixture.Kernel.Start(fixture.Executor);
        fixture.PublishInventory(3);
        fixture.AdvanceUntilIdle();

        var snapshot = Pin(fixture, AgentView, KernelFixture._agent);
        Assert.That(snapshot.Snapshot.IsAddressed, Is.False, "no codec: honestly unaddressed");
        Assert.That(snapshot.Snapshot.Coverage.IsFull, Is.True);

        var save = snapshot.Snapshot.Nodes.Single(node => node.Key == "save");
        Assert.That(save.Role, Is.EqualTo(NodeRole.Button));
        Assert.That(save.Capabilities.Single().Capability, Is.EqualTo(KernelFixture._invoke));
        Assert.That(save.Capabilities.Single().Available, Is.True);
        Assert.That(snapshot.Snapshot.Nodes.Any(node => node.Key == "secret"), Is.False, "a hidden node never appears in an agent materialization");
        Assert.That(snapshot.Lookup.Lookup(new FieldPath("nodes/secret/attributes/label")), Is.EqualTo(FieldLookup.OutOfScope));

        var inventory = snapshot.Snapshot.Sources.Single();
        Assert.That(inventory.Fields.Single().Value, Is.EqualTo(FieldValue.Of(3L)));
        Assert.That(inventory.RedactedFieldNames, Is.EqualTo(_expected2), "the sensitive source field is presence-without-content");
    }

    [Test]
    public void APinnedSnapshotIsImmuneToLaterMutations()
    {
        var fixture = BuildWithViews();
        fixture.Kernel.Start(fixture.Executor);
        fixture.AdvanceUntilIdle();

        var snapshot = Pin(fixture, AgentView, KernelFixture._agent);
        var pinnedRevision = snapshot.Snapshot.Basis.Revision;

        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Changed"), Sensitivity.Standard) }), observer: null);
        fixture.AdvanceUntilIdle();

        Assert.That(snapshot.Lookup.Lookup(new FieldPath("nodes/save/attributes/label")), Is.EqualTo(FieldLookup.Present(FieldValue.Of("Save"))), "every page of a pinned snapshot describes one revision (observation-state.md §4)");
        Assert.That(snapshot.Snapshot.Basis.Revision, Is.EqualTo(pinnedRevision));
    }

    [Test]
    public void RecordFamilyExposureIsIndependentOfAgentExposure()
    {
        var recorder = new Principal(Principal.WellKnownKinds.TestHarness, "recorder");
        var fixture = new KernelFixture(start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(RecordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Registry.RegisterStateSource(new StateSourceRegistration("record-only", new StateSourceContractDescriptor("record-only", ImmutableArray.CreateRange(new[] { new SourceFieldSchema("flag", FieldType.Boolean, Sensitivity.Standard) }), agentVisible: false, recordVisible: true, maxDocumentBytes: 1024), StateSourceClass.RevisionBound));
        fixture.Kernel.Start(fixture.Executor);
        fixture.AdvanceUntilIdle();

        var record = Pin(fixture, RecordView, recorder);
        Assert.That(record.Snapshot.Sources.Any(source => source.Key == "record-only"), Is.True);

        var agent = Pin(fixture, AgentView, KernelFixture._agent);
        Assert.That(agent.Snapshot.Sources.Any(source => source.Key == "record-only"), Is.False);
        Assert.That(agent.Lookup.Lookup(new FieldPath("sources/record-only/flag")), Is.EqualTo(FieldLookup.OutOfScope), "hidden and unregistered sources answer identically");
    }

    [Test]
    public void RefusalIsExistenceConcealingAcrossAllThreeCauses()
    {
        var fixture = BuildWithViews();
        fixture.Kernel.Start(fixture.Executor);

        var unbound = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, new Principal("UnknownKind", "nobody"), "root", unbound);
        var unregistered = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot("nope", KernelFixture._agent, "root", unregistered);
        var mismatch = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(RecordView, KernelFixture._agent, "root", mismatch);
        fixture.AdvanceUntilIdle();

        Assert.That(unbound.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));
        Assert.That(unregistered.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));
        Assert.That(mismatch.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));
    }

    [Test]
    public void PinCapacityRefusesExplicitly()
    {
        var fixture = BuildWithViews(maxPinnedSnapshots: 1);
        fixture.Kernel.Start(fixture.Executor);

        Pin(fixture, AgentView, KernelFixture._agent);
        var second = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", second);
        fixture.AdvanceUntilIdle();
        Assert.That(second.Refused.Single().Reason, Is.EqualTo("CapacityExhausted"));
    }

    [Test]
    public void ReleasingAPinFreesItsSlot()
    {
        var fixture = BuildWithViews(maxPinnedSnapshots: 1);
        fixture.Kernel.Start(fixture.Executor);

        var observer = new RecordingSnapshotObserver();
        var operation = fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();
        Assert.That(observer.Pinned, Has.Count.EqualTo(1));

        fixture.Kernel.ReleaseSnapshot(operation);
        fixture.AdvanceUntilIdle();
        Pin(fixture, AgentView, KernelFixture._agent);
    }

    [Test]
    public void AScopedViewExcludesNodesOutsideItsSubtree()
    {
        var fixture = new KernelFixture(start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "panel", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        var visibleToAll = new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain, KernelFixture.HumanDomain, KernelFixture.RecordDomain }));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("panel", NodeRole.Container, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, visibleToAll));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("inside", NodeRole.Button, "panel", ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, visibleToAll));
        fixture.Kernel.Start(fixture.Executor);

        var snapshot = Pin(fixture, AgentView, KernelFixture._agent, scope: "panel");
        Assert.That(snapshot.Snapshot.Nodes.Select(node => node.Key), Is.EqualTo(_expected), "the subtree only — 'save' and 'secret' are outside the scope");
        Assert.That(snapshot.Lookup.Lookup(new FieldPath("nodes/save/attributes/label")), Is.EqualTo(FieldLookup.OutOfScope));
    }

    [Test]
    public void AParentOutsideTheMaterializationIsACoverageConditionNotALeak()
    {
        var fixture = new KernelFixture(start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        var agentVisible = new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain }));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("hidden-parent", NodeRole.Container, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("orphaned", NodeRole.Button, "hidden-parent", ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, agentVisible));
        fixture.Kernel.Start(fixture.Executor);

        var snapshot = Pin(fixture, AgentView, KernelFixture._agent);
        var orphaned = snapshot.Snapshot.Nodes.Single(node => node.Key == "orphaned");
        Assert.That(orphaned.Parent, Is.Null);
        Assert.That(snapshot.Snapshot.Coverage.TryGetReason(new FieldPath("nodes/orphaned/parent"), out var reason), Is.True);
        Assert.That(reason, Is.EqualTo(CoverageReason.OutOfScope));
    }

    [Test]
    public void ARequestCanNarrowButNeverWidenTheRegisteredScope()
    {
        var fixture = new KernelFixture(start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "panel", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        var visibleToAgent = new ExposurePolicy(ImmutableArray.CreateRange(new[] { KernelFixture.AgentDomain }));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("panel", NodeRole.Container, parent: null, ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, visibleToAgent));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("inside", NodeRole.Button, "panel", ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, visibleToAgent));
        fixture.Kernel.Registry.RegisterNode(new NodeRegistration("hidden-inside", NodeRole.Button, "panel", ImmutableArray<NodeAttribute>.Empty, ImmutableArray<CapabilityDeclaration>.Empty, ExposurePolicy.Hidden));
        fixture.Kernel.Start(fixture.Executor);

        var widened = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", widened);
        var outside = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "save", outside);
        var hidden = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "hidden-inside", hidden);
        var unknown = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "never-registered", unknown);
        fixture.AdvanceUntilIdle();

        Assert.That(widened.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));
        Assert.That(outside.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));
        Assert.That(hidden.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"), "a hidden descendant and an unknown key answer identically — no existence oracle");
        Assert.That(unknown.Refused.Single().Reason, Is.EqualTo("ViewUnavailable"));

        var narrowed = Pin(fixture, AgentView, KernelFixture._agent, scope: "inside");
        Assert.That(narrowed.Snapshot.Nodes.Select(node => node.Key), Is.EqualTo(_expected3), "a registered, visible descendant narrows the contract scope");
    }

    [Test]
    public void UpdateMayRaiseButNeverLowerConfidentiality()
    {
        var fixture = BuildWithViews();
        fixture.Kernel.Start(fixture.Executor);
        var baseline = Pin(fixture, AgentView, KernelFixture._agent);
        Assert.That(baseline.Snapshot.Nodes.Single(node => node.Key == "save").Attributes.Single(attribute => attribute.Name == "label").Redacted, Is.False);

        var raise = new RecordingRegistrationObserver();
        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Classified"), Sensitivity.Sensitive) }), raise);
        fixture.AdvanceUntilIdle();
        Assert.That(raise.Receipt!.Succeeded, Is.True, "raising an attribute's confidentiality against the registered attribute is allowed");

        var raised = Pin(fixture, AgentView, KernelFixture._agent);
        Assert.That(raised.Snapshot.Nodes.Single(node => node.Key == "save").Attributes.Single(attribute => attribute.Name == "label").Redacted, Is.True);

        var lower = new RecordingRegistrationObserver();
        fixture.Kernel.Registry.UpdateAttributes(fixture.SaveNode, ImmutableArray.CreateRange(new[] { new NodeAttribute("label", FieldValue.Of("Public"), Sensitivity.Standard) }), lower);
        fixture.AdvanceUntilIdle();
        Assert.That(lower.Receipt!.Succeeded, Is.False, "lowering a Sensitive attribute back to Standard is refused");

        var after = Pin(fixture, AgentView, KernelFixture._agent);
        Assert.That(after.Snapshot.Nodes.Single(node => node.Key == "save").Attributes.Single(attribute => attribute.Name == "label").Redacted, Is.True, "the refused lowering changed nothing");
        Assert.That(after.Snapshot.Basis.Revision, Is.EqualTo(raised.Snapshot.Basis.Revision), "the refused update does not advance the revision");
    }

    [Test]
    public void TeardownAnswersEveryObserverExactlyOnce()
    {
        var fixture = BuildWithViews();
        fixture.Kernel.Start(fixture.Executor);
        fixture.Kernel.TearDown();
        var late = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", late);
        fixture.AdvanceUntilIdle();

        Assert.That(late.Refused.Single().Reason, Is.EqualTo("TornDown"));
        Assert.That(late.Pinned, Is.Empty);
    }
}
