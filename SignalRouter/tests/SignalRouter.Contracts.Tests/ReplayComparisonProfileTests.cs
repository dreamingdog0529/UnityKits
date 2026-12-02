using System;
using System.Collections.Immutable;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class ReplayComparisonProfileTests
{
    private static readonly string[] _source4 = new[] { "nodes//save" };
    private static readonly string[] _source3 = new[] { "value", "label" };
    private static readonly string[] _source2 = new[] { "value" };
    private static readonly string[] _source = new[] { "label" };

    private static ReplayComparisonProfile Profile(ImmutableArray<ComparedNodeRule>? nodeRules = null, ImmutableArray<ItemKeyRule>? itemKeyRules = null, ImmutableArray<CollectionRule>? collectionRules = null, ImmutableArray<ExtensionPolicy>? extensions = null, ImmutableArray<ContractVersion>? projectable = null) => new(TestData.ComparisonProfile, TestData.RecordView, "root", new RedactionPolicyId("default-redaction"), ReplayComparisonProfile.MatchByAuthorKey, nodeRules ?? ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, itemKeyRules ?? ImmutableArray<ItemKeyRule>.Empty, collectionRules ?? ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, requireCompleteForScope: true, extensions ?? ImmutableArray<ExtensionPolicy>.Empty, projectable ?? ImmutableArray<ContractVersion>.Empty);

    [Test]
    public void AMinimalProfileIsDefaultStrict()
    {
        var profile = Profile();

        Assert.That(profile.NodeMatching, Is.EqualTo("AuthorKey"));
        Assert.That(profile.NodeRules.Length, Is.Zero, "empty rules mean every field compares");
        Assert.That(profile.RequireCompleteForScope, Is.True);
        Assert.That(profile.ProjectableFromVersions.Length, Is.Zero);
    }

    [Test]
    public void RuleSetsMustBeSortedAndUnique()
    {
        AssertEx.Throws<ArgumentException>(() => Profile(nodeRules: ImmutableArray.CreateRange(new[] { new ComparedNodeRule("button", ImmutableArray.CreateRange(_source)), new ComparedNodeRule("button", ImmutableArray.CreateRange(_source2)) })));
        AssertEx.Throws<ArgumentException>(() => Profile(collectionRules: ImmutableArray.CreateRange(new[] { new CollectionRule("nodes/list/items", CollectionComparison.Set), new CollectionRule("nodes/list/items", CollectionComparison.Ordered) })));
        AssertEx.Throws<ArgumentException>(() => Profile(extensions: ImmutableArray.CreateRange(new[] { new ExtensionPolicy("ext-b", mandatory: false), new ExtensionPolicy("ext-a", mandatory: true) })));
        AssertEx.Throws<ArgumentException>(() => _ = new ComparedNodeRule("button", ImmutableArray.CreateRange(_source3)));
        AssertEx.Throws<ArgumentException>(() => Profile(itemKeyRules: ImmutableArray.CreateRange(new[] { new ItemKeyRule("nodes/list/items", "key"), new ItemKeyRule("nodes/list/items", "id") })));
    }

    [Test]
    public void RulePathsFollowTheFieldPathGrammar()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new CollectionRule("/nodes/save", CollectionComparison.Ordered));
        AssertEx.Throws<ArgumentException>(() => _ = new ComparedNodeRule("button", ImmutableArray.CreateRange(_source4)));
        AssertEx.Throws<ArgumentException>(() => _ = new ItemKeyRule("nodes/list/", "key"));
    }

    [Test]
    public void ProjectableVersionsMustBeStrictlyOlderAscendingUnique()
    {
        AssertEx.Throws<ArgumentException>(() => Profile(projectable: ImmutableArray.CreateRange(new[] { new ContractVersion(1, 0) })));
        AssertEx.Throws<ArgumentException>(() => Profile(projectable: ImmutableArray.CreateRange(new[] { new ContractVersion(2, 0) })));
    }

    [Test]
    public void ComponentValidationFailsFast()
    {
        AssertEx.Throws<ArgumentException>(() => _ = new ReplayComparisonProfile(default, TestData.RecordView, "root", new RedactionPolicyId("default-redaction"), ReplayComparisonProfile.MatchByAuthorKey, ImmutableArray<ComparedNodeRule>.Empty, ImmutableArray<ComparedSourceRule>.Empty, ImmutableArray<ItemKeyRule>.Empty, ImmutableArray<CollectionRule>.Empty, ImmutableArray<NormalizationRule>.Empty, true, ImmutableArray<ExtensionPolicy>.Empty, ImmutableArray<ContractVersion>.Empty));
        AssertEx.Throws<ArgumentOutOfRangeException>(() => _ = new CollectionRule("nodes/list/items", (CollectionComparison)7));
        Assert.That(NormalizationRule.Identity, Is.EqualTo("Identity"));
    }

    [Test]
    public void ADiffCarriesAtLeastOneRecordingSafeEntry()
    {
        var entry = new SemanticDiffEntry("nodes/save/attributes/label", "ValueMismatch", "Save", "Store");
        var diff = new SemanticDiff(ImmutableArray.CreateRange(new[] { entry }));

        Assert.That(diff.Entries[0].Recorded, Is.EqualTo("Save"));
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticDiff(ImmutableArray<SemanticDiffEntry>.Empty));
        AssertEx.Throws<ArgumentException>(() => _ = new SemanticDiffEntry(string.Empty, "ValueMismatch", "a", "b"));
    }
}
