using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SignalRouter.Contracts;

namespace SignalRouter.Contracts.Tests;

public sealed class CompletenessDifferentialTests
{
    private static readonly string[] _expected = new[] { "a/a", "z" };
    private static readonly string[] _segmentAlphabet =
    {
        "a",
        "b",
        "ab",
        "nodes",
        "save",
        "save2",
        "sources",
        "attributes",
        "label",
        "x",
    };

    private static readonly CompletenessReason[] _reasons = Enum.GetValues<CompletenessReason>();

    [Test]
    public void ProductionAgreesWithTheFrozenReferenceOverTheGeneratedCorpus()
    {
        var random = new Random(20260726); // 種は固定です。コーパスはテストの一部になっています
        for (var iteration = 0; iteration < 500; iteration++)
        {
            var regions = GenerateDistinctRegions(random, count: random.Next(0, 9));
            var input = regions
                .Select(region => (Region: region, Reason: _reasons[random.Next(_reasons.Length)]))
                .ToArray();
            var maxEntries = random.Next(1, 8);
            var rootTruncated = random.Next(2) == 0;

            var reference = CompletenessReferenceModel.Build(input, maxEntries, rootTruncated);
            var production = CompletenessMap.From(
                input
                    .Select(pair => new CompletenessEntry(new FieldPath(pair.Region), pair.Reason))
                    .ToArray(),
                maxEntries,
                rootTruncated
            );

            AssertSameShape(reference, production, iteration);
            foreach (var query in GenerateQueries(random, regions))
            {
                AssertSameAnswers(reference, production, query, iteration);
            }
        }
    }

    [Test]
    public void SegmentBoundariesNeverMatchByStringPrefix()
    {
        // 仕様自身の例です。`nodes/save` は `nodes/save/attributes/label` を覆いますが、
        // `nodes/save2` は決して覆いません（observation-state.md §3）。
        var map = CompletenessMap.From(
            new[]
            {
                new CompletenessEntry(new FieldPath("nodes/save"), CompletenessReason.Redacted),
            },
            maxEntries: 4
        );

        Assert.That(
            map.TryGetReason(new FieldPath("nodes/save/attributes/label"), out var reason),
            Is.True
        );
        Assert.That(reason, Is.EqualTo(CompletenessReason.Redacted));
        Assert.That(map.TryGetReason(new FieldPath("nodes/save2"), out _), Is.False);
        Assert.That(map.IsCompleteUnder(new FieldPath("nodes/save2")), Is.True);
        Assert.That(map.IsCompleteUnder(new FieldPath("nodes/save")), Is.False);
        Assert.That(
            map.IsCompleteUnder(new FieldPath("nodes")),
            Is.False,
            "an entry inside the subtree"
        );
    }

    [Test]
    public void FoldingIsDeepestFirstWithOrdinalLastTies()
    {
        // 上限が3のところへエントリが4つ入るケースです。枠の1つはルートのマーカーに使われるので、
        // 残るのは2つです。一番深いもの（"a/b/c"）が最初に畳まれて、深さ2で並んだもの
        // （"a/b" と "a/a"）は、序数で最後のもの（"a/b"）から畳まれます。
        var map = CompletenessMap.From(
            new[]
            {
                new CompletenessEntry(new FieldPath("a/a"), CompletenessReason.Virtualized),
                new CompletenessEntry(new FieldPath("a/b"), CompletenessReason.Virtualized),
                new CompletenessEntry(new FieldPath("a/b/c"), CompletenessReason.Virtualized),
                new CompletenessEntry(new FieldPath("z"), CompletenessReason.Stale),
            },
            maxEntries: 3
        );

        Assert.That(map.RootTruncated, Is.True);
        Assert.That(
            map.Entries.Select(entry => entry.Region.Value).ToArray(),
            Is.EqualTo(_expected)
        );
    }

    private static void AssertSameShape(
        CompletenessReferenceModel reference,
        CompletenessMap production,
        int iteration
    )
    {
        Assert.That(
            production.RootTruncated,
            Is.EqualTo(reference.RootTruncated),
            $"iteration {iteration}: rootTruncated diverged"
        );
        Assert.That(
            production.Entries.Select(entry => (entry.Region.Value, entry.Reason)).ToArray(),
            Is.EqualTo(reference.Entries.Select(pair => (pair.Region, pair.Reason)).ToArray()),
            $"iteration {iteration}: surviving entries diverged"
        );
    }

    private static void AssertSameAnswers(
        CompletenessReferenceModel reference,
        CompletenessMap production,
        string query,
        int iteration
    )
    {
        var referenceAnswered = reference.TryGetReason(query, out var referenceReason);
        var productionAnswered = production.TryGetReason(
            new FieldPath(query),
            out var productionReason
        );
        Assert.That(
            productionAnswered,
            Is.EqualTo(referenceAnswered),
            $"iteration {iteration}: TryGetReason presence diverged for '{query}'"
        );
        if (referenceAnswered)
        {
            Assert.That(
                productionReason,
                Is.EqualTo(referenceReason),
                $"iteration {iteration}: TryGetReason reason diverged for '{query}'"
            );
        }

        Assert.That(
            production.IsCompleteUnder(new FieldPath(query)),
            Is.EqualTo(reference.IsCompleteUnder(query)),
            $"iteration {iteration}: IsCompleteUnder diverged for '{query}'"
        );
    }

    private static List<string> GenerateDistinctRegions(Random random, int count)
    {
        var regions = new HashSet<string>(StringComparer.Ordinal);
        while (regions.Count < count)
        {
            regions.Add(GeneratePath(random));
        }

        return regions.ToList();
    }

    private static IEnumerable<string> GenerateQueries(Random random, List<string> regions)
    {
        // 領域そのもの、その下、そして関係のないパスで問い合わせます。最長一致の答えが
        // ずれやすいのは、ちょうどそういう場所です。
        foreach (var region in regions)
        {
            yield return region;
            yield return region + "/" + _segmentAlphabet[random.Next(_segmentAlphabet.Length)];
        }

        for (var i = 0; i < 8; i++)
        {
            yield return GeneratePath(random);
        }
    }

    private static string GeneratePath(Random random)
    {
        var depth = random.Next(1, 6);
        var segments = new string[depth];
        for (var i = 0; i < depth; i++)
        {
            segments[i] = _segmentAlphabet[random.Next(_segmentAlphabet.Length)];
        }

        return string.Join("/", segments);
    }
}
