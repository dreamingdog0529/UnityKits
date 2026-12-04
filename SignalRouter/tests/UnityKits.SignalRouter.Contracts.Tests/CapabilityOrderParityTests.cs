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
    private static ObservedCapability Capability(string id) => new(new CapabilityId(id), available: true);

    [Test]
    public void CanonicalComparisonMatchesOrdinalIdOrderOverTheCorpus()
    {
        var ids = new[] { "Invoke", "Invok", "Invoke2", "Invoke@x", "Invoke@", "a", "a@1", "a@1.0", "Cap", "Cap2", "Cap@", "z", "0", "@", "@@", "com.example.app:Rotate" };
        var corpus = new List<ObservedCapability>();
        foreach (var id in ids)
        {
            corpus.Add(Capability(id));
        }

        for (var i = 0; i < corpus.Count; i++)
        {
            for (var j = 0; j < corpus.Count; j++)
            {
                var expected = Math.Sign(string.CompareOrdinal(corpus[i].Capability.Value, corpus[j].Capability.Value));
                var actual = Math.Sign(ObservedCapability.CompareCanonical(corpus[i], corpus[j]));
                Assert.That(actual, Is.EqualTo(expected), $"order diverged for '{corpus[i].Capability.Value}' vs '{corpus[j].Capability.Value}'");
            }
        }
    }

    [Test]
    public void ConstructionKeepsAlreadySortedImmutableInputWithoutReordering()
    {
        var sorted = ImmutableArray.CreateRange(new[] { Capability("Cap"), Capability("Cap2") });
        var node = new ObservedNode("n", NodeRole.Button, null, ImmutableArray<ObservedAttribute>.Empty, sorted, 0);

        Assert.That(node.Capabilities, Is.EqualTo(sorted), "canonical order verified, input kept");

        var reversed = ImmutableArray.CreateRange(new[] { Capability("Cap2"), Capability("Cap") });
        var normalized = new ObservedNode("n", NodeRole.Button, null, ImmutableArray<ObservedAttribute>.Empty, reversed, 0);

        Assert.That(normalized.Capabilities[0].Capability.Value, Is.EqualTo("Cap"), "unordered input is normalized to the same canonical order");
    }
}
