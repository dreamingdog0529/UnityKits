using System;
using System.Collections.Generic;
using System.Globalization;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// 2 つの <see cref="SignalStateSnapshot"/> インスタンス間で見つかった差異を分類する。
    /// </summary>
    public enum SignalDiffKind
    {
        /// <summary>期待される項目またはフィールドが実際のスナップショットに存在しなかった。</summary>
        Missing = 0,

        /// <summary>予期しない項目またはフィールドが実際のスナップショットに存在した。</summary>
        Unexpected = 1,

        /// <summary>項目またはフィールドの値が期待されるスナップショットと実際のスナップショットで異なった。</summary>
        Changed = 2,
    }

    /// <summary>
    /// 2 つの <see cref="SignalStateSnapshot"/> インスタンスの比較時に検出された 1 件の差異を表す。
    /// </summary>
    public sealed class SignalDiffEntry : IEquatable<SignalDiffEntry>
    {
        /// <summary><see cref="SignalDiffEntry"/> の新しいインスタンスを初期化する。</summary>
        public SignalDiffEntry(string path, SignalDiffKind kind, string? expected, string? actual)
        {
            Path = path ?? throw new ArgumentNullException(nameof(path));
            Kind = kind;
            Expected = expected;
            Actual = actual;
        }

        /// <summary>異なる要素のドット区切りパスを取得する。</summary>
        public string Path { get; }

        /// <summary>差異の種類を取得する。</summary>
        public SignalDiffKind Kind { get; }

        /// <summary>期待される文字列表現を、存在する場合に取得する。</summary>
        public string? Expected { get; }

        /// <summary>実際の文字列表現を、存在する場合に取得する。</summary>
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
    /// <see cref="SignalStateComparer"/> の比較動作を構成する。
    /// </summary>
    public sealed class SignalComparisonOptions
    {
        private HashSet<string>? _ignoredPaths;

        /// <summary>比較時に無視するドット区切りパスまたはプレフィックスの集合を取得する。</summary>
        public ISet<string>? IgnoredPaths => _ignoredPaths;

        /// <summary>浮動小数点値を比較する際に使う数値許容誤差を取得する。</summary>
        public double FloatTolerance { get; private set; }

        /// <summary><see cref="SignalComparisonOptions"/> の新しいインスタンスを作成する。</summary>
        public static SignalComparisonOptions Create() => new SignalComparisonOptions();

        /// <summary>比較時に無視するドット区切りパスまたはプレフィックスを追加する。</summary>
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

        /// <summary>比較時に無視する複数のドット区切りパスまたはプレフィックスを追加する。</summary>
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

        /// <summary>浮動小数点比較のための非負の有限な許容誤差を設定する。</summary>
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
    /// 2 つの <see cref="SignalStateSnapshot"/> インスタンスの比較結果を表す。
    /// </summary>
    public sealed class SignalComparisonResult
    {
        /// <summary>差異ゼロを表す共有の <see cref="SignalComparisonResult"/> を取得する。</summary>
        public static SignalComparisonResult Equal { get; } =
            new SignalComparisonResult(Array.Empty<SignalDiffEntry>());

        /// <summary>指定した差異で <see cref="SignalComparisonResult"/> の新しいインスタンスを初期化する。</summary>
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

        /// <summary>比較されたスナップショットが等しいかどうかを示す値を取得する。</summary>
        public bool IsEqual => Differences.Count == 0;

        /// <summary>検出された差異の読み取り専用リストを取得する。</summary>
        public IReadOnlyList<SignalDiffEntry> Differences { get; }
    }

    /// <summary>
    /// 2 つの <see cref="SignalStateSnapshot"/> インスタンスを比較し、構造または値の差異を報告する。
    /// </summary>
    public static class SignalStateComparer
    {
        /// <summary><paramref name="expected"/> スナップショットと <paramref name="actual"/> スナップショットを比較する。</summary>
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
