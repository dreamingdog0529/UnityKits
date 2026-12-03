using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class RealCodecIntegrationTests
{
    private static readonly ViewContractRef _agentView = new(new ViewContractId("agent-standard"), new ContractVersion(1, 0));

    private static readonly Principal _recorder = new(Principal.WellKnownKinds.TestHarness, "recorder");

    [Test]
    public void SnapshotsAddressAndVerifyUnderTheProductionCodec()
    {
        var fixture = new KernelFixture(codec: new DeterministicStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(_agentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        fixture.PublishInventory(3);
        fixture.AdvanceUntilIdle();

        var observer = new RecordingSnapshotObserver();
        fixture.Runtime.Control.RequestSnapshot(_agentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();

        var snapshot = observer.Pinned.Single().Snapshot;
        Assert.That(snapshot.Snapshot.IsAddressed, Is.True);
        Assert.That(snapshot.Snapshot.ContentId.DigestAlgorithmId, Is.EqualTo("sha256"));
        Assert.That(snapshot.Snapshot.ContentId.CanonicalRepresentationVersion, Is.EqualTo(1));

        var reencoded = new DeterministicStateCodec().Encode(snapshot.Materialization);
        Assert.That(reencoded.Id, Is.EqualTo(snapshot.Snapshot.ContentId));
        Assert.That(DeterministicStateCodec.Verify(snapshot.Snapshot.ContentId, reencoded.CopyPayload()), Is.True, "verify-before-use holds for the kernel-produced address");
    }

    [Test]
    public void AnUnchangedStateReaddressesToTheSameBlobAcrossRevisions()
    {
        var fixture = new KernelFixture(codec: new DeterministicStateCodec());
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var first = fixture.Runtime.Timeline.Snapshot(_recorder)[^1];

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var entries = fixture.Runtime.Timeline.Snapshot(_recorder);
        var second = entries[^1];

        Assert.That(second.Revision.Value, Is.GreaterThan(first.Revision.Value));
        Assert.That(second.ContentId, Is.EqualTo(first.ContentId), "temporal legs never influence the ContentId (ADR 0012 / guarantees §5.3 reuse)");
        Assert.That(entries.Count(entry => entry.ContentId.Equals(first.ContentId)), Is.GreaterThanOrEqualTo(2), "both timeline entries reference the one deduplicated blob");

        fixture.PublishInventory(2);
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Runtime.Timeline.Snapshot(_recorder)[^1].ContentId, Is.Not.EqualTo(first.ContentId));
    }

    [Test]
    public void TheRecordSeamProducesVerifiableMaterializations()
    {
        var recordView = new ViewContractRef(new ViewContractId("record-standard"), new ContractVersion(1, 0));
        var fixture = new KernelFixture(codec: new DeterministicStateCodec(), start: false);
        fixture.Runtime.Bootstrap.RegisterViewContract(new ViewContractDescriptor(recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Runtime.Start(fixture.Executor);
        fixture.AdvanceUntilIdle();

        var services = fixture.Runtime.RecordObservation;
        Assert.That(services.CanAddress, Is.True);
        Assert.That(services.TryMaterializeView(recordView, "root", null, out var materialization, out _), Is.True);
        Assert.That(DeterministicStateCodec.Verify(materialization!.Snapshot.ContentId, materialization.Canonical.CopyPayload()), Is.True);
        Assert.That(new DeterministicStateCodec().Decode(materialization.Canonical.CopyPayload(), materialization.Snapshot.Basis.Incarnation, materialization.Snapshot.Basis.Revision).Basis, Is.EqualTo(materialization.Snapshot.Basis), "the round trip through the seam reconstructs the exact basis");
    }
}
