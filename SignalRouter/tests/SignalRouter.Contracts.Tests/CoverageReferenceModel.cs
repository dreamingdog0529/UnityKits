using System;
using System.Collections.Generic;
using System.Linq;

namespace UnityKits.SignalRouter.Contracts.Tests;

// 参照モデルは本番のCoverageMapやFieldPathから独立させる。その表現が変わっても、ものさしとして使えるようにするため
internal sealed class CoverageReferenceModel
{
    private readonly List<(string Region, CoverageReason Reason)> _entries;

    public bool RootTruncated { get; }

    private CoverageReferenceModel(List<(string, CoverageReason)> entries, bool rootTruncated)
    {
        this._entries = entries;
        RootTruncated = rootTruncated;
    }

    public static CoverageReferenceModel Build(IReadOnlyList<(string Region, CoverageReason Reason)> input, int maxEntries, bool rootTruncated)
    {
        var unique = new SortedDictionary<string, CoverageReason>(StringComparer.Ordinal);
        foreach (var (region, reason) in input)
        {
            unique.Add(region, reason); // 領域の重複は、呼び出し側の間違いです
        }

        var budget = rootTruncated ? maxEntries - 1 : maxEntries;
        if (unique.Count > budget)
        {
            rootTruncated = true;
            budget = maxEntries - 1;
            var foldOrder = unique.Keys.OrderByDescending(region => Segments(region).Length).ThenByDescending(region => region, StringComparer.Ordinal).ToList();
            foreach (var region in foldOrder)
            {
                if (unique.Count <= budget)
                {
                    break;
                }

                unique.Remove(region);
            }
        }

        return new CoverageReferenceModel(unique.Select(pair => (pair.Key, pair.Value)).ToList(), rootTruncated);
    }

    public IReadOnlyList<(string Region, CoverageReason Reason)> Entries => _entries;

    public bool TryGetReason(string path, out CoverageReason reason)
    {
        var pathSegments = Segments(path);
        var bestLength = -1;
        reason = default;
        foreach (var (region, entryReason) in _entries)
        {
            var regionSegments = Segments(region);
            if (regionSegments.Length > bestLength && IsSegmentPrefix(regionSegments, pathSegments))
            {
                bestLength = regionSegments.Length;
                reason = entryReason;
            }
        }

        if (bestLength >= 0)
        {
            return true;
        }

        if (RootTruncated)
        {
            reason = CoverageReason.BudgetTruncated;
            return true;
        }

        return false;
    }

    public bool IsFullUnder(string regionPrefix)
    {
        if (RootTruncated)
        {
            return false;
        }

        var prefixSegments = Segments(regionPrefix);
        foreach (var (region, _) in _entries)
        {
            var entrySegments = Segments(region);
            if (IsSegmentPrefix(prefixSegments, entrySegments) || IsSegmentPrefix(entrySegments, prefixSegments))
            {
                return false;
            }
        }

        return true;
    }

    private static string[] Segments(string path) => path.Split('/');

    private static bool IsSegmentPrefix(string[] prefix, string[] path)
    {
        if (prefix.Length > path.Length)
        {
            return false;
        }

        for (var i = 0; i < prefix.Length; i++)
        {
            if (!string.Equals(prefix[i], path[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
