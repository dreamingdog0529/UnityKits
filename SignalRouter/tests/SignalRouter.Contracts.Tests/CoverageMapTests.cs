using System.Linq;
using NUnit.Framework;

namespace UnityKits.SignalRouter.Contracts.Tests;

public sealed class CoverageMapTests
{
    private static readonly string[] _expected2 = new[] { "nodes/a", "sources/inventory" };
    private static readonly string[] _expected = new[] { "nodes/save", "sources/inventory" };

    private static CoverageEntry Entry(string region, CoverageReason reason) => new(new FieldPath(region), reason);

    [Test]
    public void TheEmptyMapIsFullAndAnswersNothing()
    {
        Assert.That(CoverageMap.Full.IsFull, Is.True);
        Assert.That(CoverageMap.Full.TryGetReason(new FieldPath("nodes/save/attributes/label"), out _), Is.False);
        Assert.That(CoverageMap.Full.IsFullUnder(new FieldPath("nodes")), Is.True);
    }

    [Test]
    public void PrefixMatchingIsSegmentWiseNeverTextual()
    {
        var map = CoverageMap.From(new[] { Entry("nodes/save", CoverageReason.Virtualized) }, maxEntries: 16);

        Assert.That(map.TryGetReason(new FieldPath("nodes/save/attributes/label"), out var reason), Is.True);
        Assert.That(reason, Is.EqualTo(CoverageReason.Virtualized));
        Assert.That(map.TryGetReason(new FieldPath("nodes/save2/attributes/label"), out _), Is.False, "'nodes/save' must never cover 'nodes/save2' — matching is per segment");
    }

    [Test]
    public void TheLongestMatchingPrefixWins()
    {
        var map = CoverageMap.From(new[] { Entry("nodes", CoverageReason.Virtualized), Entry("nodes/save", CoverageReason.Redacted) }, maxEntries: 16);

        Assert.That(map.TryGetReason(new FieldPath("nodes/save/attributes/label"), out var deep), Is.True);
        Assert.That(deep, Is.EqualTo(CoverageReason.Redacted));
        Assert.That(map.TryGetReason(new FieldPath("nodes/other"), out var shallow), Is.True);
        Assert.That(shallow, Is.EqualTo(CoverageReason.Virtualized));
    }

    [Test]
    public void ThePrefixIsAUniqueKeyRegardlessOfReason()
    {
        AssertEx.Throws<System.ArgumentException>(() => CoverageMap.From(new[] { Entry("nodes/save", CoverageReason.Virtualized), Entry("nodes/save", CoverageReason.Redacted) }, maxEntries: 16));
    }

    [Test]
    public void EntriesAreOrdinallySortedRegardlessOfInputOrder()
    {
        var map = CoverageMap.From(new[] { Entry("sources/inventory", CoverageReason.Stale), Entry("nodes/save", CoverageReason.Virtualized) }, maxEntries: 16);

        Assert.That(map.Entries.Select(entry => entry.Region.Value), Is.EqualTo(_expected));
    }

    [Test]
    public void CoalescingFoldsDeepestFirstAndNeverExceedsTheBound()
    {
        var map = CoverageMap.From(new[] { Entry("nodes/a", CoverageReason.Virtualized), Entry("nodes/b/attributes/x", CoverageReason.BudgetTruncated), Entry("nodes/c/attributes/y", CoverageReason.BudgetTruncated), Entry("sources/inventory", CoverageReason.Stale) }, maxEntries: 3);

        Assert.That(map.RootTruncated, Is.True);
        Assert.That(map.Entries.Length, Is.LessThanOrEqualTo(2));
        Assert.That(map.Entries.Select(entry => entry.Region.Value), Is.EqualTo(_expected2));

        Assert.That(map.TryGetReason(new FieldPath("nodes/b/attributes/x"), out var folded), Is.True);
        Assert.That(folded, Is.EqualTo(CoverageReason.BudgetTruncated));
        Assert.That(map.IsFull, Is.False);
    }

    [Test]
    public void RootTruncationAnswersEveryUnlistedPath()
    {
        var map = CoverageMap.From(new[] { Entry("sources/inventory", CoverageReason.Stale) }, maxEntries: 16, rootTruncated: true);

        Assert.That(map.TryGetReason(new FieldPath("nodes/anything"), out var reason), Is.True);
        Assert.That(reason, Is.EqualTo(CoverageReason.BudgetTruncated));
        Assert.That(map.TryGetReason(new FieldPath("sources/inventory/count"), out var specific), Is.True);
        Assert.That(specific, Is.EqualTo(CoverageReason.Stale), "the specific entry still wins");
        Assert.That(map.IsFullUnder(new FieldPath("nodes")), Is.False);
    }

    [Test]
    public void IsFullUnderSeesBothAncestorsAndDescendants()
    {
        var map = CoverageMap.From(new[] { Entry("nodes/save/attributes/label", CoverageReason.BudgetTruncated) }, maxEntries: 16);

        Assert.That(map.IsFullUnder(new FieldPath("nodes/save")), Is.False, "a descendant entry");
        Assert.That(map.IsFullUnder(new FieldPath("nodes/save/attributes/label")), Is.False, "the entry itself");
        Assert.That(map.IsFullUnder(new FieldPath("nodes/other")), Is.True);
    }
}
