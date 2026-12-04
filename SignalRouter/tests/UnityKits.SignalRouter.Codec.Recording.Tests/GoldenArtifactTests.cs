using System;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Sessions;

namespace UnityKits.SignalRouter.Sessions.Tests;

public sealed class GoldenArtifactTests
{
    private const string ExpectedHex = "53525245020006676F6C64656E05696E632D31013D1745787465726E616C4D75746174696F6E" + "4261727269657200000000000000000000000000000000000000000000000000000000000000" + "010365787400F4EF5FCCC7";

    [Test]
    public void TheMinimalSessionBytesAreFrozen()
    {
        var store = new InMemorySessionStore();
        using (var writer = new SessionWriter(store.Create("golden")))
        {
            writer.WriteHeader("golden", "inc-1");
            writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(0, 0, 0, 1, "ext", ImmutableArray<OperationId>.Empty));
        }

        var actual = Convert.ToHexString(store.ReadAll("golden", ArtifactRoundTripTests._limits.MaxSessionBytes));
        Assert.That(actual, Is.EqualTo(ExpectedHex));
    }

    [Test]
    public void SharedPrimitiveBoundariesMatchTheAdr0012Worksheet()
    {
        var store = new InMemorySessionStore();
        using (var writer = new SessionWriter(store.Create("prims")))
        {
            writer.WriteHeader("prims", "inc-1");
            writer.AppendCheckpoint(EvidenceCheckpoint.ExternalMutationBarrier(127, 0, 0, 128, "ext", ImmutableArray<OperationId>.Empty));
        }

        var hex = Convert.ToHexString(store.ReadAll("prims", ArtifactRoundTripTests._limits.MaxSessionBytes));
        Assert.That(hex, Does.Contain("17" + Convert.ToHexString(System.Text.Encoding.ASCII.GetBytes("ExternalMutationBarrier"))), "framed strings are varuint-length + strict UTF-8");
    }
}
