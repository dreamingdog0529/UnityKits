using System;
using System.Collections.Generic;
using System.Linq;

namespace MasterSheet.Core;

public enum HeaderDiffKind
{
    Match,

    MissingTrailingColumns,

    ExtraColumns,

    ReorderedOrRenamed,
}

public sealed class SchemaHeaderDiff
{
    public SchemaHeaderDiff(
        HeaderDiffKind kind,
        IReadOnlyList<string> actualHeaders,
        IReadOnlyList<string> expectedHeaders,
        IReadOnlyList<string> missingTrailingColumns,
        IReadOnlyList<string> conflictingColumns
    )
    {
        Kind = kind;
        ActualHeaders = actualHeaders;
        ExpectedHeaders = expectedHeaders;
        MissingTrailingColumns = missingTrailingColumns;
        ConflictingColumns = conflictingColumns;
    }

    public HeaderDiffKind Kind { get; }

    public IReadOnlyList<string> ActualHeaders { get; }

    public IReadOnlyList<string> ExpectedHeaders { get; }

    public IReadOnlyList<string> MissingTrailingColumns { get; }

    public IReadOnlyList<string> ConflictingColumns { get; }

    public bool IsCompatibleWithEnsureHeaders =>
        Kind is HeaderDiffKind.Match or HeaderDiffKind.MissingTrailingColumns;

    public bool IsValidForImport => Kind == HeaderDiffKind.Match;

    public string ImportErrorCode =>
        Kind switch
        {
            HeaderDiffKind.ExtraColumns => "HeaderExtra",
            HeaderDiffKind.MissingTrailingColumns => "HeaderMissing",
            HeaderDiffKind.ReorderedOrRenamed => "HeaderMismatch",
            _ => "HeaderMismatch",
        };

    public static SchemaHeaderDiff Compare(
        IReadOnlyList<string> actualHeaders,
        IReadOnlyList<string> expectedHeaders
    )
    {
        if (actualHeaders == null)
        {
            throw new ArgumentNullException(nameof(actualHeaders));
        }

        if (expectedHeaders == null)
        {
            throw new ArgumentNullException(nameof(expectedHeaders));
        }

        // スプレッドシートがよく残す、末尾の空っぽなヘッダーのセルを取り除きます。
        var actual = actualHeaders.ToList();
        while (actual.Count > 0 && string.IsNullOrWhiteSpace(actual[actual.Count - 1]))
        {
            actual.RemoveAt(actual.Count - 1);
        }

        var expected = expectedHeaders.ToList();

        if (
            actual.Count == expected.Count
            && actual.SequenceEqual(expected, StringComparer.Ordinal)
        )
        {
            return new SchemaHeaderDiff(
                HeaderDiffKind.Match,
                actual,
                expected,
                Array.Empty<string>(),
                Array.Empty<string>()
            );
        }

        if (actual.Count < expected.Count)
        {
            var prefixOk = true;
            for (var i = 0; i < actual.Count; i++)
            {
                if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
                {
                    prefixOk = false;
                    break;
                }
            }

            if (prefixOk)
            {
                var missing = expected.Skip(actual.Count).ToList();
                return new SchemaHeaderDiff(
                    HeaderDiffKind.MissingTrailingColumns,
                    actual,
                    expected,
                    missing,
                    Array.Empty<string>()
                );
            }

            var conflicts = new List<string>();
            for (var i = 0; i < actual.Count && i < expected.Count; i++)
            {
                if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
                {
                    conflicts.Add($"{actual[i]}→{expected[i]}");
                }
            }

            return new SchemaHeaderDiff(
                HeaderDiffKind.ReorderedOrRenamed,
                actual,
                expected,
                Array.Empty<string>(),
                conflicts
            );
        }

        var expectedPrefixOk = true;
        for (var i = 0; i < expected.Count; i++)
        {
            if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
            {
                expectedPrefixOk = false;
                break;
            }
        }

        if (expectedPrefixOk)
        {
            var extra = actual.Skip(expected.Count).ToList();
            return new SchemaHeaderDiff(
                HeaderDiffKind.ExtraColumns,
                actual,
                expected,
                Array.Empty<string>(),
                extra
            );
        }

        var renameConflicts = new List<string>();
        for (var i = 0; i < expected.Count; i++)
        {
            if (!string.Equals(actual[i], expected[i], StringComparison.Ordinal))
            {
                renameConflicts.Add($"{actual[i]}→{expected[i]}");
            }
        }

        return new SchemaHeaderDiff(
            HeaderDiffKind.ReorderedOrRenamed,
            actual,
            expected,
            Array.Empty<string>(),
            renameConflicts
        );
    }

    public static SchemaHeaderDiff Compare(SheetTable table, MasterSchema schema) =>
        Compare(table.Headers, schema.HeaderLabels);

    public override string ToString()
    {
        return Kind switch
        {
            HeaderDiffKind.Match => "Headers match.",
            HeaderDiffKind.MissingTrailingColumns =>
                $"Missing trailing columns: {string.Join(", ", MissingTrailingColumns)}",
            HeaderDiffKind.ExtraColumns =>
                $"Extra columns: {string.Join(", ", ConflictingColumns)}",
            HeaderDiffKind.ReorderedOrRenamed =>
                $"Header mismatch: {string.Join(", ", ConflictingColumns)}",
            _ => Kind.ToString(),
        };
    }
}
