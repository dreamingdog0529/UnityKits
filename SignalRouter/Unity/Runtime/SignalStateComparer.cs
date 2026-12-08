using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// Categorizes a difference found between two <see cref="SignalStateSnapshot"/> instances.
    /// </summary>
    public enum SignalDiffKind
    {
        /// <summary>An expected item or field was absent in the actual snapshot.</summary>
        Missing = 0,

        /// <summary>An unexpected item or field was present in the actual snapshot.</summary>
        Unexpected = 1,

        /// <summary>An item or field value differed between expected and actual snapshots.</summary>
        Changed = 2,
    }

    /// <summary>
    /// Describes a single difference detected when comparing two <see cref="SignalStateSnapshot"/> instances.
    /// </summary>
    public sealed class SignalDiffEntry : IEquatable<SignalDiffEntry>
    {
        /// <summary>Initializes a new <see cref="SignalDiffEntry"/>.</summary>
        public SignalDiffEntry(string path, SignalDiffKind kind, string? expected, string? actual)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Kind = kind;
            Expected = expected;
            Actual = actual;
        }

        /// <summary>Gets the dotted path of the differing element.</summary>
        public string Path { get; }

        /// <summary>Gets the kind of difference.</summary>
        public SignalDiffKind Kind { get; }

        /// <summary>Gets the expected string representation, if any.</summary>
        public string? Expected { get; }

        /// <summary>Gets the actual string representation, if any.</summary>
        public string? Actual { get; }

        /// <inheritdoc />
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

        /// <inheritdoc />
        public override bool Equals(object? obj) => Equals(obj as SignalDiffEntry);

        /// <inheritdoc />
        public override int GetHashCode() => HashCode.Combine(Path, Kind, Expected, Actual);

        /// <inheritdoc />
        public override string ToString() =>
            Path + " [" + Kind + "] expected=" + (Expected ?? "<none>") + " actual=" + (Actual ?? "<none>");
    }

    /// <summary>
    /// Configures comparison behavior for <see cref="SignalStateComparer"/>.
    /// </summary>
    public sealed class SignalComparisonOptions
    {
        private HashSet<string>? _ignoredPaths;

        /// <summary>Gets the set of dotted paths (or prefixes) ignored during comparison.</summary>
        public ISet<string>? IgnoredPaths => _ignoredPaths;

        /// <summary>Gets the numeric tolerance used when comparing floating-point values.</summary>
        public double FloatTolerance { get; private set; }

        /// <summary>Creates a new <see cref="SignalComparisonOptions"/> instance.</summary>
        public static SignalComparisonOptions Create() => new SignalComparisonOptions();

        /// <summary>Adds a dotted path or prefix to ignore during comparison.</summary>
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

        /// <summary>Adds multiple dotted paths or prefixes to ignore during comparison.</summary>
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

        /// <summary>Sets the non-negative finite tolerance for floating-point comparisons.</summary>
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

    /// <summary>
    /// Represents the result of comparing two <see cref="SignalStateSnapshot"/> instances.
    /// </summary>
    public sealed class SignalComparisonResult
    {
        /// <summary>Gets a shared <see cref="SignalComparisonResult"/> representing zero differences.</summary>
        public static SignalComparisonResult Equal { get; } =
            new SignalComparisonResult(Array.Empty<SignalDiffEntry>());

        /// <summary>Initializes a new <see cref="SignalComparisonResult"/> with the specified differences.</summary>
        public SignalComparisonResult(IReadOnlyList<SignalDiffEntry> differences)
        {
            if (differences is null)
            {
                throw new ArgumentNullException(nameof(differences));
            }

            if (differences.Count == 0)
            {
                Differences = Array.Empty<SignalDiffEntry>();
            }
            else
            {
                var copy = new List<SignalDiffEntry>(differences.Count);
                for (var i = 0; i < differences.Count; i++)
                {
                    var entry = differences[i];
                    if (entry is null)
                    {
                        throw new ArgumentException("Differences must not contain null entries.", nameof(differences));
                    }

                    copy.Add(entry);
                }

                Differences = copy.AsReadOnly();
            }
        }

        internal SignalComparisonResult(IReadOnlyList<SignalDiffEntry> differences, bool trustReadOnly)
        {
            Differences = differences;
        }

        /// <summary>Gets a value indicating whether the compared snapshots are equal.</summary>
        public bool IsEqual => Differences.Count == 0;

        /// <summary>Gets the read-only list of detected differences.</summary>
        public IReadOnlyList<SignalDiffEntry> Differences { get; }
    }

    /// <summary>
    /// Compares two <see cref="SignalStateSnapshot"/> instances and reports structural or value differences.
    /// </summary>
    public static class SignalStateComparer
    {
        /// <summary>Compares <paramref name="expected"/> and <paramref name="actual"/> snapshots.</summary>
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

            return diffs.Count == 0
                ? SignalComparisonResult.Equal
                : new SignalComparisonResult(diffs.AsReadOnly(), trustReadOnly: true);
        }

        private static void CompareNodes(
            IReadOnlyList<SignalNodeSnapshot> expectedNodes,
            IReadOnlyList<SignalNodeSnapshot> actualNodes,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            var i = 0;
            var j = 0;
            while (i < expectedNodes.Count && j < actualNodes.Count)
            {
                var exp = expectedNodes[i];
                var act = actualNodes[j];
                var cmp = string.CompareOrdinal(exp.Id, act.Id);
                if (cmp < 0)
                {
                    var prefix = "nodes." + exp.Id;
                    if (!IsIgnored(prefix, ignored))
                    {
                        diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, exp.Kind.ToString(), null));
                    }

                    i++;
                }
                else if (cmp > 0)
                {
                    var prefix = "nodes." + act.Id;
                    if (!IsIgnored(prefix, ignored))
                    {
                        diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, act.Kind.ToString()));
                    }

                    j++;
                }
                else
                {
                    var prefix = "nodes." + exp.Id;
                    if (!IsIgnored(prefix, ignored))
                    {
                        CompareSingleNode(prefix, exp, act, ignored, tolerance, diffs);
                    }

                    i++;
                    j++;
                }
            }

            while (i < expectedNodes.Count)
            {
                var exp = expectedNodes[i++];
                var prefix = "nodes." + exp.Id;
                if (!IsIgnored(prefix, ignored))
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, exp.Kind.ToString(), null));
                }
            }

            while (j < actualNodes.Count)
            {
                var act = actualNodes[j++];
                var prefix = "nodes." + act.Id;
                if (!IsIgnored(prefix, ignored))
                {
                    diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, act.Kind.ToString()));
                }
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
            CompareRange(prefix + ".range", expected.Range, actual.Range, ignored, tolerance, diffs);
            CompareOptions(prefix + ".options", expected.Options, actual.Options, ignored, diffs);
            CompareValueMap(prefix + ".attributes", expected.Attributes, actual.Attributes, ignored, tolerance, diffs);
        }

        private static void CompareRange(
            string prefix,
            SignalRange? expected,
            SignalRange? actual,
            ISet<string>? ignored,
            double tolerance,
            List<SignalDiffEntry> diffs
        )
        {
            if (expected is null && actual is null)
            {
                return;
            }

            if (IsIgnored(prefix, ignored))
            {
                return;
            }

            if (expected is not null && actual is null)
            {
                diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, FormatRange(expected), null));
                return;
            }

            if (expected is null && actual is not null)
            {
                diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, FormatRange(actual)));
                return;
            }

            CompareDouble(prefix + ".min", expected!.Min, actual!.Min, ignored, tolerance, diffs);
            CompareDouble(prefix + ".max", expected.Max, actual.Max, ignored, tolerance, diffs);

            var stepPath = prefix + ".step";
            if (!IsIgnored(stepPath, ignored))
            {
                if (expected.Step.HasValue && !actual.Step.HasValue)
                {
                    diffs.Add(
                        new SignalDiffEntry(
                            stepPath,
                            SignalDiffKind.Missing,
                            expected.Step.Value.ToString("R", CultureInfo.InvariantCulture),
                            null
                        )
                    );
                }
                else if (!expected.Step.HasValue && actual.Step.HasValue)
                {
                    diffs.Add(
                        new SignalDiffEntry(
                            stepPath,
                            SignalDiffKind.Unexpected,
                            null,
                            actual.Step.Value.ToString("R", CultureInfo.InvariantCulture)
                        )
                    );
                }
                else if (expected.Step.HasValue && actual.Step.HasValue)
                {
                    CompareDouble(stepPath, expected.Step.Value, actual.Step.Value, ignored, tolerance, diffs);
                }
            }
        }

        private static void CompareOptions(
            string prefix,
            SignalOptions? expected,
            SignalOptions? actual,
            ISet<string>? ignored,
            List<SignalDiffEntry> diffs
        )
        {
            if (expected is null && actual is null)
            {
                return;
            }

            if (IsIgnored(prefix, ignored))
            {
                return;
            }

            if (expected is not null && actual is null)
            {
                diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Missing, string.Join(",", expected.Items), null));
                return;
            }

            if (expected is null && actual is not null)
            {
                diffs.Add(new SignalDiffEntry(prefix, SignalDiffKind.Unexpected, null, string.Join(",", actual.Items)));
                return;
            }

            if (!expected!.Equals(actual))
            {
                diffs.Add(
                    new SignalDiffEntry(
                        prefix,
                        SignalDiffKind.Changed,
                        string.Join(",", expected.Items),
                        string.Join(",", actual!.Items)
                    )
                );
            }
        }

        private static void CompareDouble(
            string path,
            double expected,
            double actual,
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

            if (tolerance > 0 && Math.Abs(expected - actual) <= tolerance)
            {
                return;
            }

            diffs.Add(
                new SignalDiffEntry(
                    path,
                    SignalDiffKind.Changed,
                    expected.ToString("R", CultureInfo.InvariantCulture),
                    actual.ToString("R", CultureInfo.InvariantCulture)
                )
            );
        }

        private static string FormatRange(SignalRange range)
        {
            if (range.Step.HasValue)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0:R}, {1:R}] step={2:R}",
                    range.Min,
                    range.Max,
                    range.Step.Value
                );
            }

            return string.Format(CultureInfo.InvariantCulture, "[{0:R}, {1:R}]", range.Min, range.Max);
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

            if (SignalValue.NumericEquals(expected, actual))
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
                if (
                    path.Length > entry.Length
                    && path[entry.Length] == '.'
                    && path.StartsWith(entry, StringComparison.Ordinal)
                )
                {
                    return true;
                }
            }

            return false;
        }
    }
}
