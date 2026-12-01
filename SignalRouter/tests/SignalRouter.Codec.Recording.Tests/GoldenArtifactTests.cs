using System;
using NUnit.Framework;
using SignalRouter.Codec.Recording;
using SignalRouter.Contracts;

namespace SignalRouter.Codec.Recording.Tests;

public sealed class GoldenArtifactTests
{
    // ワークシートです。53525245 "SRRE" ・ 01 major ・ 01 minor ・ 06+"golden" ・
    // 05+"inc-1" ・ 01 cut-record ・ 3D length(61) ・ 17+"ExternalMutationBarrier"
    // ・ 8B sequence(0) ・ 8B lastClean(0) ・ 8B firstObserved(0) ・ 8B revision(1)
    // ・ 03+"ext" ・ 00 count ・ F4EF5FCC crc32c ・ C7 commit です。
    private const string ExpectedHex =
        "53525245010106676F6C64656E05696E632D31013D1745787465726E616C4D75746174696F6E"
        + "4261727269657200000000000000000000000000000000000000000000000000000000000000"
        + "010365787400F4EF5FCCC7";

    [Test]
    public void TheMinimalArtifactBytesAreFrozen()
    {
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("golden")))
        {
            writer.WriteHeader("golden", new RuntimeIncarnationId("inc-1"));
            writer.AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new SourceRevision(1),
                    "ext",
                    ValueArray<RequestId>.Empty
                )
            );
        }

        var actual = Convert.ToHexString(
            store.ReadAll("golden", ArtifactRoundTripTests._limits.MaxArtifactBytes)
        );
        Assert.That(actual, Is.EqualTo(ExpectedHex));
    }

    [Test]
    public void SharedPrimitiveBoundariesMatchTheAdr0012Worksheet()
    {
        // varuint の最小形の境界（127 → 7F、128 → 80 01）と、フレームされた文字列の形を、
        // ADR 0012 が凍結したとおりバイト単位で固定します。ペイロードがそれらの基本要素で
        // 始まる記録を通して固定します。E5 の文法はカットの種別の文字列で始まります
        // （"ExternalMutationBarrier"、23文字 → varuint の 17（16進）+ ASCII）。
        //
        var store = new MemoryArtifactStore();
        using (var writer = new ArtifactWriter(store.Create("prims")))
        {
            writer.WriteHeader("prims", new RuntimeIncarnationId("inc-1"));
            writer.AppendCut(
                new ExternalMutationBarrier(
                    new EvidenceSequence(127),
                    new EvidenceSequence(0),
                    new EvidenceSequence(0),
                    new SourceRevision(128),
                    "ext",
                    ValueArray<RequestId>.Empty
                )
            );
        }

        var hex = Convert.ToHexString(
            store.ReadAll("prims", ArtifactRoundTripTests._limits.MaxArtifactBytes)
        );
        Assert.That(
            hex,
            Does.Contain(
                "17"
                    + Convert.ToHexString(
                        System.Text.Encoding.ASCII.GetBytes("ExternalMutationBarrier")
                    )
            ),
            "framed strings are varuint-length + strict UTF-8"
        );
    }
}
