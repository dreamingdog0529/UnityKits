using System;
using System.Collections.Generic;

namespace SignalRouter.Contracts
{
    public readonly struct CompletenessEntry : IEquatable<CompletenessEntry>
    {
        public CompletenessEntry(FieldPath region, CompletenessReason reason)
        {
            if (region.IsDefault)
            {
                throw new ArgumentException(
                    "A completeness entry requires a region.",
                    nameof(region)
                );
            }

            if (
                reason < CompletenessReason.Virtualized
                || reason > CompletenessReason.UnsupportedContract
            )
            {
                throw new ArgumentException(
                    "A completeness entry requires a defined reason.",
                    nameof(reason)
                );
            }

            Region = region;
            Reason = reason;
        }

        public FieldPath Region { get; }

        public CompletenessReason Reason { get; }

        public bool IsDefault => Region.IsDefault;

        public bool Equals(CompletenessEntry other) =>
            Region.Equals(other.Region) && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is CompletenessEntry other && Equals(other);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Region.GetHashCode(), (int)Reason);

        public override string ToString() => $"{Region}: {Reason}";

        public static bool operator ==(CompletenessEntry left, CompletenessEntry right) =>
            left.Equals(right);

        public static bool operator !=(CompletenessEntry left, CompletenessEntry right) =>
            !left.Equals(right);
    }

    public sealed class CompletenessMap : IEquatable<CompletenessMap>
    {
        private CompletenessMap(ValueArray<CompletenessEntry> entries, bool rootTruncated)
        {
            Entries = entries;
            RootTruncated = rootTruncated;
        }

        public static CompletenessMap Complete { get; } =
            new CompletenessMap(ValueArray<CompletenessEntry>.Empty, rootTruncated: false);

        public static CompletenessMap From(
            IReadOnlyList<CompletenessEntry> entries,
            int maxEntries,
            bool rootTruncated = false
        )
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            if (maxEntries < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxEntries),
                    "The entry bound is at least one."
                );
            }

            var byRegion = new SortedDictionary<string, CompletenessEntry>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                if (entry.IsDefault)
                {
                    throw new ArgumentException("Entries must be non-default.", nameof(entries));
                }

                if (byRegion.ContainsKey(entry.Region.Value))
                {
                    // 接頭辞は、理由が何であっても一意なキーです。
                    throw new ArgumentException(
                        $"Duplicate completeness region '{entry.Region}'.",
                        nameof(entries)
                    );
                }

                byRegion.Add(entry.Region.Value, entry);
            }

            // スロットが 1 つ、ルートのマーカーのために予約してあります。マップに収まるまで、
            // 一番深いエントリを (同点なら序数で最後のものを) そこへ折り畳みます。
            var budget = rootTruncated ? maxEntries - 1 : maxEntries;
            if (byRegion.Count > budget)
            {
                rootTruncated = true;
                budget = maxEntries - 1;
                var ordered = new List<CompletenessEntry>(byRegion.Values);
                ordered.Sort(DeepestFirstThenOrdinalLast);
                for (var i = 0; byRegion.Count > budget && i < ordered.Count; i++)
                {
                    byRegion.Remove(ordered[i].Region.Value);
                }
            }

            if (byRegion.Count == 0 && !rootTruncated)
            {
                return Complete;
            }

            var sorted = new List<CompletenessEntry>(byRegion.Values);
            return new CompletenessMap(ValueArray<CompletenessEntry>.From(sorted), rootTruncated);
        }

        public ValueArray<CompletenessEntry> Entries { get; }

        public bool RootTruncated { get; }

        public bool IsComplete => Entries.Count == 0 && !RootTruncated;

        public bool TryGetReason(FieldPath path, out CompletenessReason reason)
        {
            if (path.IsDefault)
            {
                throw new ArgumentException("A non-default path is required.", nameof(path));
            }

            // 1 つのパスに対する接頭辞同士では、区間が多いほど文字列が長くなります。なので、
            // 序数の値の長さが、区間を数えなくても同じ「一番長い接頭辞」の順序になります。
            var bestLength = -1;
            reason = default;
            var entries = Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry.Region.IsSegmentPrefixOf(path) && entry.Region.Value.Length > bestLength)
                {
                    bestLength = entry.Region.Value.Length;
                    reason = entry.Reason;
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

        public bool IsCompleteUnder(FieldPath regionPrefix)
        {
            if (regionPrefix.IsDefault)
            {
                throw new ArgumentException(
                    "A non-default prefix is required.",
                    nameof(regionPrefix)
                );
            }

            if (RootTruncated)
            {
                return false;
            }

            var entries = Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                // サブツリーの中にあるエントリか、それをカバーする祖先のエントリがあると、
                // その領域は不完全になります。
                if (
                    regionPrefix.IsSegmentPrefixOf(entries[i].Region)
                    || entries[i].Region.IsSegmentPrefixOf(regionPrefix)
                )
                {
                    return false;
                }
            }

            return true;
        }

        public bool Equals(CompletenessMap? other) =>
            other != null && RootTruncated == other.RootTruncated && Entries.Equals(other.Entries);

        public override bool Equals(object? obj) => Equals(obj as CompletenessMap);

        public override int GetHashCode() =>
            ContractGrammar.CombineHashes(Entries.GetHashCode(), RootTruncated ? 1 : 0);

        public override string ToString() =>
            IsComplete ? "Complete" : $"{Entries.Count} regions{(RootTruncated ? " + root" : "")}";

        private static int DeepestFirstThenOrdinalLast(
            CompletenessEntry left,
            CompletenessEntry right
        )
        {
            var byDepth = right.Region.SegmentCount.CompareTo(left.Region.SegmentCount);
            if (byDepth != 0)
            {
                return byDepth;
            }

            return string.CompareOrdinal(right.Region.Value, left.Region.Value);
        }
    }
}
