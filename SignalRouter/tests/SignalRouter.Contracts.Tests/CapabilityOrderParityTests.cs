using System;
using System.Collections.Generic;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Contracts.Tests;

public sealed class CapabilityOrderParityTests
{
    private static MaterializedCapability Capability(string id, int major, int minor) =>
        new(
            new CapabilityContractRef(
                new CapabilityContractId(id),
                new ContractVersion(major, minor)
            ),
            available: true
        );

    private static string LegacyKey(MaterializedCapability capability) =>
        capability.Contract.Id.Value + "@" + capability.Contract.Version;

    [Test]
    public void PiecewiseComparisonMatchesTheLegacyStringKeyOverTheCorpus()
    {
        // 敵意のある識別子たちです。id の中に '@' があるもの、互いの前半部分になっている id、
        // バージョンの境界に数字がくっついたもの、複数桁のバージョンです。
        var ids = new[]
        {
            "Invoke",
            "Invok",
            "Invoke2",
            "Invoke@x",
            "Invoke@",
            "a",
            "a@1",
            "a@1.0",
            "Cap",
            "Cap2",
            "Cap@",
            "z",
            "0",
            "@",
            "@@",
            "com.example.app:Rotate",
        };
        var versions = new[]
        {
            (0, 0),
            (1, 0),
            (1, 9),
            (1, 10),
            (2, 3),
            (9, 0),
            (10, 0),
            (123, 456),
        };
        var corpus = new List<MaterializedCapability>();
        foreach (var id in ids)
        {
            foreach (var (major, minor) in versions)
            {
                corpus.Add(Capability(id, major, minor));
            }
        }

        for (var i = 0; i < corpus.Count; i++)
        {
            for (var j = 0; j < corpus.Count; j++)
            {
                var expected = Math.Sign(
                    string.CompareOrdinal(LegacyKey(corpus[i]), LegacyKey(corpus[j]))
                );
                var actual = Math.Sign(
                    MaterializedCapability.CompareCanonical(corpus[i], corpus[j])
                );
                Assert.That(
                    actual,
                    Is.EqualTo(expected),
                    $"order diverged for '{LegacyKey(corpus[i])}' vs '{LegacyKey(corpus[j])}'"
                );
            }
        }
    }

    [Test]
    public void ConstructionKeepsAlreadySortedImmutableInputWithoutReordering()
    {
        var sorted = ValueArray<MaterializedCapability>.From(
            new[]
            {
                Capability("Cap2", 1, 0), // "Cap2@1.0" < "Cap@1.0" です（'2' < '@'）。
                Capability("Cap", 1, 0),
            }
        );
        var node = new MaterializedNode(
            new AuthorKey("n"),
            NodeRole.Button,
            null,
            ValueArray<MaterializedAttribute>.Empty,
            sorted,
            0
        );

        Assert.That(node.Capabilities, Is.EqualTo(sorted), "canonical order verified, input kept");

        var reversed = ValueArray<MaterializedCapability>.From(
            new[] { Capability("Cap", 1, 0), Capability("Cap2", 1, 0) }
        );
        var normalized = new MaterializedNode(
            new AuthorKey("n"),
            NodeRole.Button,
            null,
            ValueArray<MaterializedAttribute>.Empty,
            reversed,
            0
        );

        Assert.That(
            normalized.Capabilities[0].Contract.Id.Value,
            Is.EqualTo("Cap2"),
            "unordered input is normalized to the same canonical order"
        );
    }
}
