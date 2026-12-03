using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

[TestFixture]
public sealed class StateStoreTests
{
    [Test]
    public void PublishReplacesTheDocumentAndAdvancesRevision()
    {
        using var kernel = KernelTests.BuildKernel();
        kernel.State.Publish("game.state", writer => writer.Set("score", 1).Set("hp", 2));
        Assert.That(kernel.State.Revision, Is.EqualTo(1));
        kernel.State.Publish("game.state", writer => writer.Set("score", 3).Set("hp", 2));
        Assert.That(kernel.State.Revision, Is.EqualTo(2));
        Assert.That(kernel.State.GetDocument("game.state")!["score"], Is.EqualTo(StateValue.FromInt32(3)));
    }

    [Test]
    public void PublishingIdenticalContentDoesNotAdvanceRevision()
    {
        using var kernel = KernelTests.BuildKernel();
        kernel.State.Publish("game.state", writer => writer.Set("score", 1).Set("hp", 2));
        kernel.State.Publish("game.state", writer => writer.Set("score", 1).Set("hp", 2));
        Assert.That(kernel.State.Revision, Is.EqualTo(1));
    }

    [Test]
    public void PublishingUnknownFieldThrows()
    {
        using var kernel = KernelTests.BuildKernel();
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    kernel.State.Publish("game.state", writer => writer.Set("mana", 1));
                }
            )
        );
    }

    [Test]
    public void PublishingWrongKindThrows()
    {
        using var kernel = KernelTests.BuildKernel();
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    kernel.State.Publish("game.state", writer => writer.Set("score", "high"));
                }
            )
        );
    }

    [Test]
    public void SnapshotHashIsStableForTheSameContent()
    {
        using var first = KernelTests.BuildKernel();
        using var second = KernelTests.BuildKernel();
        first.State.Publish("game.state", writer => writer.Set("score", 4).Set("hp", 8));
        second.State.Publish("game.state", writer => writer.Set("hp", 8).Set("score", 4));
        Assert.That(second.State.GetSnapshot().Hash, Is.EqualTo(first.State.GetSnapshot().Hash));
    }

    [Test]
    public void SnapshotHashChangesWithContent()
    {
        using var kernel = KernelTests.BuildKernel();
        kernel.State.Publish("game.state", writer => writer.Set("score", 4).Set("hp", 8));
        var before = kernel.State.GetSnapshot().Hash;
        kernel.State.Publish("game.state", writer => writer.Set("score", 5).Set("hp", 8));
        Assert.That(kernel.State.GetSnapshot().Hash, Is.Not.EqualTo(before));
    }

    [Test]
    public void PredicateEvaluationUsesTheLatestSnapshot()
    {
        using var kernel = KernelTests.BuildKernel();
        kernel.State.Publish("game.state", writer => writer.Set("score", 12).Set("hp", 8));
        var predicate = StatePredicate.And(StatePredicate.GreaterThanOrEqual("game.state", "score", StateValue.FromInt32(10)), StatePredicate.Equals("game.state", "hp", StateValue.FromInt32(8)));
        Assert.That(kernel.State.Evaluate(predicate), Is.True);
        Assert.That(kernel.State.Evaluate(StatePredicate.Not(predicate)), Is.False);
    }

    [Test]
    public void PredicateCanonicalFormIsStable()
    {
        var predicate = StatePredicate.GreaterThan("game.state", "score", StateValue.FromInt32(10));
        Assert.That(predicate.ToCanonicalString(), Is.EqualTo("(game.state.score > Int32:10)"));
    }

    [Test]
    public void NaNStateValuesAreRejected()
    {
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    StateValue.FromDouble(double.NaN);
                }
            )
        );
        Assert.Throws<ArgumentException>(
            (System.Action)(
                () =>
                {
                    StateValue.FromDouble(double.PositiveInfinity);
                }
            )
        );
    }
}

[TestFixture]
public sealed class IdentityTests
{
    [Test]
    public void ContentHashRoundTripsThroughText()
    {
        var hash = CanonicalStateCodec.Instance.Hash(new Dictionary<string, IReadOnlyDictionary<string, StateValue>>());
        var parsed = ContentHash.Parse(hash.ToString());
        Assert.That(parsed, Is.EqualTo(hash));
        Assert.That(hash.ToString(), Has.Length.EqualTo(64));
    }

    [Test]
    public void ContentHashRejectsMalformedText()
    {
        Assert.Throws<FormatException>(
            (System.Action)(
                () =>
                {
                    ContentHash.Parse("xyz");
                }
            )
        );
        Assert.That(ContentHash.TryParse("ABCDEF", out _), Is.False);
    }

    [Test]
    public void OnlyOperationIdAndContentHashArePublicIdentityStructs()
    {
        var assembly = typeof(SignalKernel).Assembly;
        var forbidden = new[] { "NodeId", "CapabilityId", "RequestId", "SemanticFingerprint", "ArgumentDigest", "SecurityDomainId", "PermitId", "CutId", "SealId" };
        foreach (var name in forbidden)
        {
            Assert.That(assembly.GetType("UnityKits.SignalRouter." + name), Is.Null, name + " must not exist.");
        }
    }

    [Test]
    public void DeletedConceptsDoNotAppearInThePublicSurface()
    {
        var assembly = typeof(SignalKernel).Assembly;
        foreach (var type in assembly.GetExportedTypes())
        {
            foreach (var banned in new[] { "Seal", "Permit", "Ingress", "Envelope", "Principal", "Provenance", "Causality", "ExposurePolicy", "Materialization", "EvidenceCut" })
            {
                Assert.That(type.Name, Does.Not.Contain(banned), type.FullName);
            }
        }
    }
}
