using System;
using System.Collections.Generic;

namespace UnityKits.SignalRouter
{
    public enum SignalDiffKind
    {
        Missing = 0,
        Unexpected = 1,
        Changed = 2,
    }

    public sealed class SignalDiffEntry : IEquatable<SignalDiffEntry>
    {
        public SignalDiffEntry(string path, SignalDiffKind kind, string? expected, string? actual)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Kind = kind;
            Expected = expected;
            Actual = actual;
        }

        public string Path { get; }

        public SignalDiffKind Kind { get; }

        public string? Expected { get; }

        public string? Actual { get; }

        public bool Equals(SignalDiffEntry? other)
        {
            if (other is null)
            {
                return false;
            }

            return Kind == other.Kind
                && string.Equals(Path, other.Path, StringComparison.Ordinal)
                && string.Equals(Expected, other.Expected, StringComparison.Ordinal)
                && string.Equals(Actual, other.Actual, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj) => Equals(obj as SignalDiffEntry);

        public override int GetHashCode() => HashCode.Combine(Path, Kind, Expected, Actual);

        public override string ToString() =>
            Path + " [" + Kind + "] expected=" + (Expected ?? "<none>") + " actual=" + (Actual ?? "<none>");
    }

    public sealed class SignalComparisonOptions
    {
        private HashSet<string>? _ignoredPaths;

        public ISet<string>? IgnoredPaths => _ignoredPaths;

        public double FloatTolerance { get; private set; }

        public static SignalComparisonOptions Create() => new SignalComparisonOptions();

        public SignalComparisonOptions IgnorePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("Path must not be empty.", nameof(path));
            }

            _ignoredPaths ??= new HashSet<string>(StringComparer.Ordinal);
            _ignoredPaths.Add(path);
            return this;
        }

        public SignalComparisonOptions IgnorePaths(IEnumerable<string> paths)
        {
            if (paths is null)
            {
                throw new ArgumentNullException(nameof(paths));
            }

            foreach (var path in paths)
            {
                IgnorePath(path);
            }

            return this;
        }

        public SignalComparisonOptions WithFloatTolerance(double tolerance)
        {
            if (double.IsNaN(tolerance) || double.IsInfinity(tolerance) || tolerance < 0.0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(tolerance),
                    "FloatTolerance must be a non-negative finite number."
                );
            }

            FloatTolerance = tolerance;
            return this;
        }
    }

    public sealed class SignalComparisonResult
    {
        public static SignalComparisonResult Equal { get; } =
            new SignalComparisonResult(Array.Empty<SignalDiffEntry>());

        public SignalComparisonResult(IReadOnlyList<SignalDiffEntry> differences)
        {
            Differences = differences ?? throw new ArgumentNullException(nameof(differences));
        }

        public bool IsEqual => Differences.Count == 0;

        public IReadOnlyList<SignalDiffEntry> Differences { get; }
    }

    public static class SignalStateComparer
    {
        public static SignalComparisonResult Compare(
            SignalStateSnapshot expected,
            SignalStateSnapshot actual,
            SignalComparisonOptions? options = null
        )
        {
            if (expected is null)
            {
                throw new ArgumentNullException(nameof(expected));
            }

            if (actual is null)
            {
                throw new ArgumentNullException(nameof(actual));
            }

            if (options is null && string.Equals(expected.Digest, actual.Digest, StringComparison.Ordinal))
            {
                return SignalComparisonResult.Equal;
            }

            var diffs = new List<SignalDiffEntry>();
            var ignored = options?.IgnoredPaths;
            var tolerance = options?.FloatTolerance ?? 0.0;

            CompareNodes(expected.Nodes, actual.Nodes, ignored, tolerance, diffs);
            CompareStates(expected.States, actual.States, ignored, tolerance, diffs);

            return diffs.Count == 0 ? SignalComparisonResult.Equal : new SignalComparisonResult(diffs.AsReadOnly());
        }

        private static void CompareNodes(
            IReadOnlyList<SignalNodeSnapshot> expectedNodes,
            IReadOnlyList<SignalNodeSnapshot> actualNodes,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            var expectedById = new Dictionary<string, SignalNodeSnapshot>(expectedNodes.Count, StringComparer.Ordinal);
            for (var i = 0; i < expectedNodes.Count; i++)
            {
                expectedById[expectedNodes[i].Id] = expectedNodes[i];
            }

            var actualById = new Dictionary<string, SignalNodeSnapshot>(actualNodes.Count, StringComparer.Ordinal);
            for (var i = 0; i < actualNodes.Count; i++)
            {
                actualById[actualNodes[i].Id] = actualNodes[i];
            }

            var allIds = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var id in expectedById.Keys)
            {
                allIds.Add(id);
            }

            foreach (var id in actualById.Keys)
            {
                allIds.Add(id);
            }

            foreach (var id in allIds)
            {
                var prefix = "nodes." + id;
                if (IsIgnored(prefix, ignored))
                {
                    continue;
                }

                var hasExpected = expectedById.TryGetValue(id, out var exp);
                var hasActual = actualById.TryGetValue(id, out var act);

                if (hasExpected && !hasActual)
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, exp!.Kind.ToString(), null));
                    continue;
                }

                if (!hasExpected && hasActual)
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, act!.Kind.ToString()));
                    continue;
                }

                CompareSingleNode(prefix, exp!, act!, ignored, tolerance, diffs);
            }
        }

        private static void CompareSingleNode(
            string prefix,
            SignalNodeSnapshot expected,
            SignalNodeSnapshot actual,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            CompareText(prefix + ".kind", expected.Kind.ToString(), actual.Kind.ToString(), ignored, diffs);
            CompareText(
                prefix + ".isEnabled",
                expected.IsEnabled ? "true" : "false",
                actual.IsEnabled ? "true" : "false",
                ignored,
                diffs
            );
            CompareText(prefix + ".label", expected.Label, actual.Label, ignored, diffs);
            CompareText(prefix + ".parentId", expected.ParentId, actual.ParentId, ignored, diffs);
            CompareValue(prefix + ".value", expected.Value, actual.Value, ignored, tolerance, diffs);
            CompareText(
                prefix + ".actions",
                string.Join(",", expected.Actions),
                string.Join(",", actual.Actions),
                ignored,
                diffs
            );

            CompareValueMap(prefix + ".attributes", expected.Attributes, actual.Attributes, ignored, tolerance, diffs);
        }

        private static void CompareStates(
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>> expectedStates,
            IReadOnlyDictionary<string, IReadOnlyDictionary<string, SignalValue>> actualStates,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            var allSources = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var key in expectedStates.Keys)
            {
                allSources.Add(key);
            }

            foreach (var key in actualStates.Keys)
            {
                allSources.Add(key);
            }

            foreach (var source in allSources)
            {
                var prefix = "states." + source;
                if (IsIgnored(prefix, ignored))
                {
                    continue;
                }

                var hasExpected = expectedStates.TryGetValue(source, out var expFields);
                var hasActual = actualStates.TryGetValue(source, out var actFields);

                if (hasExpected && !hasActual)
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, "present", null));
                    continue;
                }

                if (!hasExpected && hasActual)
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, "present"));
                    continue;
                }

                CompareValueMap(prefix, expFields!, actFields!, ignored, tolerance, diffs);
            }
        }

        private static void CompareValueMap(
            string prefix,
            IReadOnlyDictionary<string, SignalValue> expected,
            IReadOnlyDictionary<string, SignalValue> actual,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            var keys = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var key in expected.Keys)
            {
                keys.Add(key);
            }

            foreach (var key in actual.Keys)
            {
                keys.Add(key);
            }

            foreach (var key in keys)
            {
                var path = prefix + "." + key;
                if (IsIgnored(path, ignored))
                {
                    continue;
                }

                var hasExp = expected.TryGetValue(key, out var expVal);
                var hasAct = actual.TryGetValue(key, out var actVal);

                if (hasExp && !hasAct)
                {
                    diffs.Add(new SignalDiffEntry(path, SignalDiffKind.Missing, expVal.ToString(), null));
                }
                else if (!hasExp && hasAct)
                {
                    diffs.Add(new SignalDiffEntry(path, SignalDiffKind.Unexpected, null, actVal.ToString()));
                }
                else
                {
                    CompareValue(path, expVal, actVal, ignored, tolerance, diffs);
                }
            }
        }

        private static void CompareValue(
            string path,
            SignalValue expected,
            SignalValue actual,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            if (IsIgnored(path, ignored))
            {
                return;
            }

            if (expected.Equals(actual))
            {
                return;
            }

            if (
                tolerance > 0
                && expected.TryGetDouble(out var expNum)
                && actual.TryGetDouble(out var actNum)
                && Math.Abs(expNum - actNum) <= tolerance
            )
            {
                return;
            }

            diffs.Add(new SignalDiffEntry(path, SignalDiffKind.Changed, expected.ToString(), actual.ToString()));
        }

        private static void CompareText(
            string path,
            string? expected,
            string? actual,
            ISet<string>? ignored,
            List<SignalDiffEntry> diffs
        )
        {
            if (IsIgnored(path, ignored))
            {
                return;
            }

            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                diffs.Add(new SignalDiffEntry(path, SignalDiffKind.Changed, expected, actual));
            }
        }

        private static bool IsIgnored(string path, ISet<string>? ignored)
        {
            if (ignored is null || ignored.Count == 0)
            {
                return false;
            }

            if (ignored.Contains(path))
            {
                return true;
            }

            foreach (var entry in ignored)
            {
                if (path.StartsWith(entry + ".", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
