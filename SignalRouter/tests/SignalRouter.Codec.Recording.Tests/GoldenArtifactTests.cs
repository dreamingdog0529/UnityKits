using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class GoldenArtifactTests
{
    private const string ExpectedHex = "53525245010106676F6C64656E05696E632D31013D1745787465726E616C4D75746174696F6E" + "4261727269657200000000000000000000000000000000000000000000000000000000000000" + "010365787400F4EF5FCCC7";

    [Test]
    public void TheMinimalArtifactBytesAreFrozen()
    {
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("golden")))
        {
            writer.WriteHeader("golden", new RuntimeIncarnationId("inc-1"));
            writer.AppendCut(EvidenceCut.ExternalMutationBarrier(new EvidenceSequence(0), new EvidenceSequence(0), new EvidenceSequence(0), new SourceRevision(1), "ext", ImmutableArray<RequestId>.Empty));
        }

        var actual = Convert.ToHexString(store.ReadAll("golden", ArtifactRoundTripTests._limits.MaxArtifactBytes));
        Assert.That(actual, Is.EqualTo(ExpectedHex));
    }

    [Test]
    public void SharedPrimitiveBoundariesMatchTheAdr0012Worksheet()
    {
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("prims")))
        {
            writer.WriteHeader("prims", new RuntimeIncarnationId("inc-1"));
            writer.AppendCut(EvidenceCut.ExternalMutationBarrier(new EvidenceSequence(127), new EvidenceSequence(0), new EvidenceSequence(0), new SourceRevision(128), "ext", ImmutableArray<RequestId>.Empty));
        }

        var hex = Convert.ToHexString(store.ReadAll("prims", ArtifactRoundTripTests._limits.MaxArtifactBytes));
        Assert.That(hex, Does.Contain("17" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes("ExternalMutationBarrier"))), "framed strings are varuint-length + strict UTF-8");
    }
}
