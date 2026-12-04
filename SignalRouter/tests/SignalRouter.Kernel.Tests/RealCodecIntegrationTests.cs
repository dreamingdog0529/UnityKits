using System.Linq;
using NUnit.Framework;
using UnityKits.SignalRouter;

namespace UnityKits.SignalRouter.Tests;

public sealed class RealCodecIntegrationTests
{
    private const string AgentView = "agent-standard";

    [Test]
    public void SnapshotsAddressAndVerifyUnderTheProductionCodec()
    {
        var fixture = new KernelFixture(codec: new DeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(AgentView, ViewFamily.Agent, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);
        fixture.PublishInventory(3);
        fixture.AdvanceUntilIdle();

        var observer = new RecordingSnapshotObserver();
        fixture.Kernel.RequestSnapshot(AgentView, KernelFixture._agent, "root", observer);
        fixture.AdvanceUntilIdle();

        var snapshot = observer.Pinned.Single().Snapshot;
        Assert.That(snapshot.Snapshot.IsAddressed, Is.True);
        Assert.That(snapshot.Snapshot.ContentDigest.Algorithm, Is.EqualTo("sha256"));

        var reencoded = new DeterministicStateCodec().Encode(snapshot.Snapshot);
        Assert.That(reencoded.ContentDigest, Is.EqualTo(snapshot.Snapshot.ContentDigest));
        Assert.That(DeterministicStateCodec.Verify(snapshot.Snapshot.ContentDigest, reencoded.CopyPayload()), Is.True, "verify-before-use holds for the kernel-produced address");
    }

    [Test]
    public void AnUnchangedStateReaddressesToTheSameBlobAcrossRevisions()
    {
        var fixture = new KernelFixture(codec: new DeterministicStateCodec());
        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var first = fixture.Kernel.Diagnostics.Timeline.Entries()[^1];

        fixture.PublishInventory(1);
        fixture.AdvanceUntilIdle();
        var entries = fixture.Kernel.Diagnostics.Timeline.Entries();
        var second = entries[^1];

        Assert.That(second.Revision, Is.GreaterThan(first.Revision));
        Assert.That(second.ContentDigest, Is.EqualTo(first.ContentDigest), "temporal legs never influence the ContentDigest (ADR 0012 / guarantees §5.3 reuse)");
        Assert.That(entries.Count(entry => entry.ContentDigest.Equals(first.ContentDigest)), Is.GreaterThanOrEqualTo(2), "both timeline entries reference the one deduplicated blob");

        fixture.PublishInventory(2);
        fixture.AdvanceUntilIdle();
        Assert.That(fixture.Kernel.Diagnostics.Timeline.Entries()[^1].ContentDigest, Is.Not.EqualTo(first.ContentDigest));
    }

    [Test]
    public void TheRecordSeamProducesVerifiableMaterializations()
    {
        const string recordView = "record-standard";
        var fixture = new KernelFixture(codec: new DeterministicStateCodec(), start: false);
        fixture.Kernel.Registry.RegisterViewContract(new ViewContractDescriptor(recordView, ViewFamily.Record, "root", maxNodes: 256, maxFieldBytes: 4096, includeKeylessNodes: false));
        fixture.Kernel.Start(fixture.Executor);
        fixture.AdvanceUntilIdle();

        var services = fixture.Kernel.Recording;
        Assert.That(services.CanAddress, Is.True);
        Assert.That(services.TryCaptureView(recordView, ContractGrammar.DefaultVersion, "root", null, out var materialization, out _), Is.True);
        Assert.That(DeterministicStateCodec.Verify(materialization!.Snapshot.ContentDigest, materialization.Canonical.CopyPayload()), Is.True);
        Assert.That(new DeterministicStateCodec().Decode(materialization.Canonical.CopyPayload(), materialization.Snapshot.Basis.InstanceId, materialization.Snapshot.Basis.Revision).Basis, Is.EqualTo(materialization.Snapshot.Basis), "the round trip through the seam reconstructs the exact basis");
    }
}
