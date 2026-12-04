using System;
using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Tests;

public sealed class ObservationTypesTests
{
    private static readonly string[] _source2 = new[] { "a-secret", "z-secret" };
    private static readonly string[] _source = new[] { "z-secret", "a-secret" };

    private static ObservationBasis Basis() => new("instance-1", 7, "agent-standard", "agent-domain", "root");

    [Test]
    public void ARecordFamilyViewMustExcludeKeylessNodes()
    {
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ViewContractDescriptor("agent-standard", ViewFamily.Record, "root", maxNodes: 16, maxFieldBytes: 256, includeKeylessNodes: true);
        });
    }

    [Test]
    public void AnUnaddressedSnapshotIsHonestAboutItsMissingContentDigest()
    {
        var snapshot = new ObservationSnapshot(Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        Assert.That(snapshot.IsAddressed, Is.False);
        Assert.That(snapshot.ContentDigest.IsDefault, Is.True);

        var addressed = snapshot.WithContentDigest(Digest.From(new byte[] { 1, 2, 3 }));
        Assert.That(addressed.IsAddressed, Is.True);
        Assert.That(addressed, Is.Not.EqualTo(snapshot), "the ContentDigest leg participates in identity");
    }

    [Test]
    public void SnapshotEqualityIsTheWholeTuple()
    {
        var left = new ObservationSnapshot(Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        var right = new ObservationSnapshot(Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        Assert.That(left, Is.EqualTo(right));

        var incomplete = new ObservationSnapshot(Basis(), ImmutableArray<ObservedNode>.Empty, ImmutableArray<ObservedSource>.Empty, CoverageMap.From(new[] { new CoverageEntry(new FieldPath("nodes"), CoverageReason.BudgetTruncated) }, maxEntries: 4));
        Assert.That(left, Is.Not.EqualTo(incomplete), "coverage participates in identity");
    }

    [Test]
    public void ObservedNodesSortAttributesAndCapabilitiesOrdinally()
    {
        var invoke = new CapabilityId("Invoke");
        var abort = new CapabilityId("Abort");
        var node = new ObservedNode("save", NodeRole.Button, parent: null, ImmutableArray.CreateRange(new[] { new ObservedAttribute("zeta", FieldValue.Of("z"), redacted: false), new ObservedAttribute("alpha", FieldValue.Of("a"), redacted: false) }), ImmutableArray.CreateRange(new[] { new ObservedCapability(invoke, available: true), new ObservedCapability(abort, available: false) }), visibleChildCount: 0);

        Assert.That(node.Attributes[0].Name, Is.EqualTo("alpha"));
        Assert.That(node.Capabilities[0].Capability, Is.EqualTo(abort));
    }

    [Test]
    public void ARedactedAttributeMarksPresenceWithoutContent()
    {
        var redacted = new ObservedAttribute("secret", default, redacted: true);
        Assert.That(redacted.Redacted, Is.True);
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ObservedAttribute("secret", FieldValue.Of("x"), redacted: true);
        });
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ObservedAttribute("plain", default, redacted: false);
        });
    }

    [Test]
    public void ASourceOmissionIsOneOfTheThreeSourceReasons()
    {
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ObservedSource("inventory", "inventory", ImmutableArray<NamedField>.Empty, ImmutableArray<string>.Empty, CoverageReason.Redacted);
        });
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ObservedSource("inventory", "inventory", ImmutableArray.CreateRange(new[] { new NamedField("count", FieldValue.Of(1L)) }), ImmutableArray<string>.Empty, CoverageReason.Stale);
        });
    }

    [Test]
    public void SourceFieldsNormalizeOrdinallyRegardlessOfInputOrder()
    {
        var shuffled = new ObservedSource("inventory", "inventory", ImmutableArray.CreateRange(new[] { new NamedField("zeta", FieldValue.Of(1L)), new NamedField("alpha", FieldValue.Of(2L)) }), ImmutableArray.CreateRange(_source), omission: null);
        var ordered = new ObservedSource("inventory", "inventory", ImmutableArray.CreateRange(new[] { new NamedField("alpha", FieldValue.Of(2L)), new NamedField("zeta", FieldValue.Of(1L)) }), ImmutableArray.CreateRange(_source2), omission: null);

        Assert.That(shuffled, Is.EqualTo(ordered));
        Assert.That(shuffled.Fields[0].Name, Is.EqualTo("alpha"));
        Assert.That(shuffled.RedactedFieldNames[0], Is.EqualTo("a-secret"));
    }

    [Test]
    public void TheSnapshotRejectsDuplicateKeysAndSortsMembers()
    {
        var node = new ObservedNode("save", NodeRole.Button, null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray<ObservedCapability>.Empty, 0);
        AssertEx.Throws<ArgumentException>(() =>
        {
            _ = new ObservationSnapshot(Basis(), ImmutableArray.CreateRange(new[] { node, node }), ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        });

        var zebra = new ObservedNode("zebra", NodeRole.Button, null, ImmutableArray<ObservedAttribute>.Empty, ImmutableArray<ObservedCapability>.Empty, 0);
        var snapshot = new ObservationSnapshot(Basis(), ImmutableArray.CreateRange(new[] { zebra, node }), ImmutableArray<ObservedSource>.Empty, CoverageMap.Full);
        Assert.That(snapshot.Nodes[0].Key, Is.EqualTo("save"));
    }
}
