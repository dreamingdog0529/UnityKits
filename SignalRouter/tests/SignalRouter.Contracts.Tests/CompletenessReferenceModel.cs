using System;
using System.Collections.Generic;
using System.Linq;

namespace SignalRouter.Contracts.Tests;

/// <summary>
/// 凍結された、テストだけの参照モデルです。observation-state.md §3 の完全性の領域の意味を、
/// 仕様の文章から直接書き写して、<see cref="string.Split(char[])"/> だけで作ってあります。
/// 本番の <see cref="CompletenessMap"/> や <see cref="FieldPath"/> からは、わざと独立させて
/// あります。その表現が変わっても、ものさしとして使えるようにするためです
/// （性能トラックの計画 P0a/P3a）。書き写した仕様の決まりは、こうです。
///
/// - 領域は、区間ごとに一致する FieldPath の前半部分です（`nodes/save` は
/// `nodes/save/attributes/label` を覆いますが、`nodes/save2` は決して覆いません）。
/// - パスに答えるのは、一番長く一致する前半部分です。エントリのない領域は完全で、
/// 空のマップも完全です。
/// - 枠の1つは、ルート領域の `BudgetTruncated` マーカー用に予約されています。上限を超えそうに
/// なると、一番深いエントリがそこへ先に畳まれます。同点のときは序数の順番で決まって
/// （序数で最後のものが先に畳まれます）。
/// </summary>
internal sealed class CompletenessReferenceModel
{
    private readonly List<(string Region, CompletenessReason Reason)> _entries;

    public bool RootTruncated { get; }

    private CompletenessReferenceModel(
        List<(string, CompletenessReason)> entries,
        bool rootTruncated
    )
    {
        this._entries = entries;
        RootTruncated = rootTruncated;
    }

    public static CompletenessReferenceModel Build(
        IReadOnlyList<(string Region, CompletenessReason Reason)> input,
        int maxEntries,
        bool rootTruncated
    )
    {
        var unique = new SortedDictionary<string, CompletenessReason>(StringComparer.Ordinal);
        foreach (var (region, reason) in input)
        {
            unique.Add(region, reason); // 領域の重複は、呼び出し側の間違いです
        }

        var budget = rootTruncated ? maxEntries - 1 : maxEntries;
        if (unique.Count > budget)
        {
            rootTruncated = true;
            budget = maxEntries - 1;
            var foldOrder = unique
                .Keys.OrderByDescending(region => Segments(region).Length)
                .ThenByDescending(region => region, StringComparer.Ordinal)
                .ToList();
            foreach (var region in foldOrder)
            {
                if (unique.Count <= budget)
                {
                    break;
                }

                unique.Remove(region);
            }
        }

        return new CompletenessReferenceModel(
            unique.Select(pair => (pair.Key, pair.Value)).ToList(),
            rootTruncated
        );
    }

    public IReadOnlyList<(string Region, CompletenessReason Reason)> Entries => _entries;

    public bool TryGetReason(string path, out CompletenessReason reason)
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
            reason = CompletenessReason.BudgetTruncated;
            return true;
        }

        return false;
    }

    public bool IsCompleteUnder(string regionPrefix)
    {
        if (RootTruncated)
        {
            return false;
        }

        var prefixSegments = Segments(regionPrefix);
        foreach (var (region, _) in _entries)
        {
            var entrySegments = Segments(region);
            if (
                IsSegmentPrefix(prefixSegments, entrySegments)
                || IsSegmentPrefix(entrySegments, prefixSegments)
            )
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
