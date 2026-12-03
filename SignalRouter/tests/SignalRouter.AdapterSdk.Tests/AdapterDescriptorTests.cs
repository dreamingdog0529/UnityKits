using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;

namespace UnityKits.SignalRouter.Adapters.Tests;

public sealed class AdapterDescriptorTests
{
    private static ImmutableArray<FramePhase> Phases => ImmutableArray.CreateRange(new[] { FramePhase.Update, FramePhase.LateUpdate });

    private static AdapterDescriptor Build(FramePhase? fence = null, int syncBound = 5, ImmutableArray<CompletionLatencyBound>? latencies = null) => new("reference-adapter", new ContractVersion(1, 0), Phases, fence ?? FramePhase.LateUpdate, ImmutableArray.CreateRange(new[] { new CapabilityProfileSupport(SdkTestData.Capability, ImmutableArray.CreateRange(new[] { SdkTestData.Applied })) }), syncBound, latencies ?? ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(SdkTestData.Applied, 1) }), ImmutableArray.CreateRange(new[] { new InputClassification("synthetic-click", InputClass.Managed), new InputClassification("external-world-mutation", InputClass.Observed) }));

    [Test]
    public void AValidDescriptorConstructs()
    {
        var descriptor = Build();
        Assert.That(descriptor.FencePhase, Is.EqualTo(FramePhase.LateUpdate));
        Assert.That(descriptor.SyncExecutionBoundMilliseconds, Is.EqualTo(5));
    }

    [Test]
    public void TheFencePhaseMustBeADeclaredPhase()
    {
        AssertEx.Throws<ArgumentException>(() => Build(fence: new FramePhase("Undeclared")));
    }

    [Test]
    public void TheSyncBoundIsNormativeAndPositive()
    {
        AssertEx.Throws<ArgumentOutOfRangeException>(() => Build(syncBound: 0));
    }

    [Test]
    public void RowsAreUniquePerCapabilityProfileAndInputClass()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new CapabilityProfileSupport(SdkTestData.Capability, ImmutableArray.CreateRange(new[] { SdkTestData.Applied, SdkTestData.Applied })));

        AssertEx.Throws<ArgumentException>(() => Build(latencies: ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(SdkTestData.Applied, 1), new CompletionLatencyBound(SdkTestData.Applied, 2) })));

        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = new CompletionLatencyBound(SdkTestData.FrameCommitted, 0));
    }

    [Test]
    public void EverySupportedProfileHasExactlyOneLatencyBound()
    {
        AssertEx.Throws<ArgumentException>(() => Build(latencies: ImmutableArray<CompletionLatencyBound>.Empty));
        AssertEx.Throws<ArgumentException>(() => Build(latencies: ImmutableArray.CreateRange(new[] { new CompletionLatencyBound(SdkTestData.Applied, 1), new CompletionLatencyBound(SdkTestData.FrameCommitted, 2) })));
    }
}
