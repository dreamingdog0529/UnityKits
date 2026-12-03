using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using NUnit.Framework;
using UnityKits.SignalRouter;
using UnityKits.SignalRouter.Predicates;
using UnityKits.SignalRouter.Sessions;
using UnityKits.SignalRouter.Sessions.Comparison;
using UnityKits.SignalRouter.Sessions.Replay;

namespace UnityKits.SignalRouter.Tests;

public sealed class CapabilityOrderParityTests
{
    private static MaterializedCapability Capability(string id, int major, int minor) => new(new CapabilityRef(new CapabilityId(id), new ContractVersion(major, minor)), available: true);

    private static string LegacyKey(MaterializedCapability capability) => capability.Capability.Id.Value + "@" + capability.Capability.Version;

    [Test]
    public void PiecewiseComparisonMatchesTheLegacyStringKeyOverTheCorpus()
    {
        var ids = new[] { "Invoke", "Invok", "Invoke2", "Invoke@x", "Invoke@", "a", "a@1", "a@1.0", "Cap", "Cap2", "Cap@", "z", "0", "@", "@@", "com.example.app:Rotate" };
        var versions = new[] { (0, 0), (1, 0), (1, 9), (1, 10), (2, 3), (9, 0), (10, 0), (123, 456) };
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
                var expected = Math.Sign(string.CompareOrdinal(LegacyKey(corpus[i]), LegacyKey(corpus[j])));
                var actual = Math.Sign(MaterializedCapability.CompareCanonical(corpus[i], corpus[j]));
                Assert.That(actual, Is.EqualTo(expected), $"order diverged for '{LegacyKey(corpus[i])}' vs '{LegacyKey(corpus[j])}'");
            }
        }
    }

    [Test]
    public void ConstructionKeepsAlreadySortedImmutableInputWithoutReordering()
    {
        var sorted = ImmutableArray.CreateRange(
            new[]
            {
                Capability("Cap2", 1, 0), // "Cap2@1.0" < "Cap@1.0" です（'2' < '@'）。
                Capability("Cap", 1, 0),
            }
        );
        var node = new MaterializedNode(new AuthorKey("n"), NodeRole.Button, null, ImmutableArray<MaterializedAttribute>.Empty, sorted, 0);

        Assert.That(node.Capabilities, Is.EqualTo(sorted), "canonical order verified, input kept");

        var reversed = ImmutableArray.CreateRange(new[] { Capability("Cap", 1, 0), Capability("Cap2", 1, 0) });
        var normalized = new MaterializedNode(new AuthorKey("n"), NodeRole.Button, null, ImmutableArray<MaterializedAttribute>.Empty, reversed, 0);

        Assert.That(normalized.Capabilities[0].Capability.Id.Value, Is.EqualTo("Cap2"), "unordered input is normalized to the same canonical order");
    }
}
