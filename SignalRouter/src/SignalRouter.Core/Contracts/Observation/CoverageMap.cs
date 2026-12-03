using System;
using System.Collections.Generic;
using System.Collections.Immutable;

namespace UnityKits.SignalRouter.Contracts
{
    public readonly struct CompletenessEntry : IEquatable<CompletenessEntry>
    {
        public CompletenessEntry(FieldPath region, CompletenessReason reason)
        {
            if (region.IsDefault)
            {
                throw new ArgumentException("A completeness entry requires a region.", nameof(region));
            }

            if (reason < CompletenessReason.Virtualized || reason > CompletenessReason.UnsupportedContract)
            {
                throw new ArgumentException("A completeness entry requires a defined reason.", nameof(reason));
            }

            Region = region;
            Reason = reason;
        }

        public FieldPath Region { get; }

        public CompletenessReason Reason { get; }

        public bool IsDefault => Region.IsDefault;

        public bool Equals(CompletenessEntry other) => Region.Equals(other.Region) && Reason == other.Reason;

        public override bool Equals(object? obj) => obj is CompletenessEntry other && Equals(other);

        public override int GetHashCode() => ContractGrammar.CombineHashes(Region.GetHashCode(), (int)Reason);

        public override string ToString() => $"{Region}: {Reason}";

        public static bool operator ==(CompletenessEntry left, CompletenessEntry right) => left.Equals(right);

        public static bool operator !=(CompletenessEntry left, CompletenessEntry right) => !left.Equals(right);
    }

    public sealed class CompletenessMap : IEquatable<CompletenessMap>
    {
        private CompletenessMap(ImmutableArray<CompletenessEntry> entries, bool rootTruncated)
        {
            Entries = entries;
            RootTruncated = rootTruncated;
        }

        public static CompletenessMap Complete { get; } = new CompletenessMap(ImmutableArray<CompletenessEntry>.Empty, rootTruncated: false);

        public static CompletenessMap From(IReadOnlyList<CompletenessEntry> entries, int maxEntries, bool rootTruncated = false)
        {
            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            if (maxEntries < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxEntries), "The entry bound is at least one.");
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
                    throw new ArgumentException($"Duplicate completeness region '{entry.Region}'.", nameof(entries));
                }

                byRegion.Add(entry.Region.Value, entry);
            }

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
            return new CompletenessMap(ImmutableArray.CreateRange(sorted), rootTruncated);
        }

        public ImmutableArray<CompletenessEntry> Entries { get; }

        public bool RootTruncated { get; }

        public bool IsComplete => Entries.Length == 0 && !RootTruncated;

        public bool TryGetReason(FieldPath path, out CompletenessReason reason)
        {
            if (path.IsDefault)
            {
                throw new ArgumentException("A non-default path is required.", nameof(path));
            }

            var bestLength = -1;
            reason = default;
            var entries = Entries;
            for (var i = 0; i < entries.Length; i++)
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
                throw new ArgumentException("A non-default prefix is required.", nameof(regionPrefix));
            }

            if (RootTruncated)
            {
                return false;
            }

            var entries = Entries;
            for (var i = 0; i < entries.Length; i++)
            {
                if (regionPrefix.IsSegmentPrefixOf(entries[i].Region) || entries[i].Region.IsSegmentPrefixOf(regionPrefix))
                {
                    return false;
                }
            }

            return true;
        }

        public bool Equals(CompletenessMap? other) => other != null && RootTruncated == other.RootTruncated && ContractGrammar.SequenceEquals(Entries, other.Entries);

        public override bool Equals(object? obj) => Equals(obj as CompletenessMap);

        public override int GetHashCode() => ContractGrammar.CombineHashes(ContractGrammar.SequenceHash(Entries), RootTruncated ? 1 : 0);

        public override string ToString() => IsComplete ? "Complete" : $"{Entries.Length} regions{(RootTruncated ? " + root" : "")}";

        private static int DeepestFirstThenOrdinalLast(CompletenessEntry left, CompletenessEntry right)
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
