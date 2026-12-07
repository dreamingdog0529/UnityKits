using System;
using System.Collections.Generic;

namespace UnityKits.MasterSerializer.Schema;

public enum HeaderDiffKind
{
    ExactMatch,
    MissingColumns,
    ExtraColumns,
    Reordered,
    Mismatched,
}

public sealed class SchemaHeaderDiff
{
    public SchemaHeaderDiff(
        HeaderDiffKind kind,
        IReadOnlyList<string> missingColumns,
        IReadOnlyList<string> extraColumns
    )
    {
        Kind = kind;
        MissingColumns = missingColumns ?? throw new ArgumentNullException(nameof(missingColumns));
        ExtraColumns = extraColumns ?? throw new ArgumentNullException(nameof(extraColumns));
    }

    public HeaderDiffKind Kind { get; }

    public IReadOnlyList<string> MissingColumns { get; }

    public IReadOnlyList<string> ExtraColumns { get; }

    public bool IsImportable => Kind == HeaderDiffKind.ExactMatch;

    internal string ImportErrorCode =>
        Kind switch
        {
            HeaderDiffKind.MissingColumns => "HeaderMissing",
            HeaderDiffKind.ExtraColumns => "HeaderExtra",
            HeaderDiffKind.Reordered => "HeaderReordered",
            _ => "HeaderMismatch",
        };

    public static SchemaHeaderDiff Compare(IReadOnlyList<string> actualHeaders, IReadOnlyList<string> expectedHeaders)
    {
        if (actualHeaders == null)
        {
            throw new ArgumentNullException(nameof(actualHeaders));
        }

        if (expectedHeaders == null)
        {
            throw new ArgumentNullException(nameof(expectedHeaders));
        }

        var actualCount = actualHeaders.Count;
        while (actualCount > 0 && string.IsNullOrWhiteSpace(actualHeaders[actualCount - 1]))
        {
            actualCount--;
        }

        var expectedCount = expectedHeaders.Count;
        if (actualCount == expectedCount)
        {
            var exact = true;
            for (var i = 0; i < expectedCount; i++)
            {
                if (!string.Equals(actualHeaders[i], expectedHeaders[i], StringComparison.Ordinal))
                {
                    exact = false;
                    break;
                }
            }

            if (exact)
            {
                return new SchemaHeaderDiff(HeaderDiffKind.ExactMatch, Array.Empty<string>(), Array.Empty<string>());
            }
        }

        var actualSet = new HashSet<string>(StringComparer.Ordinal);
        var hasDuplicateActual = false;
        for (var i = 0; i < actualCount; i++)
        {
            if (!actualSet.Add(actualHeaders[i]))
            {
                hasDuplicateActual = true;
            }
        }

        var expectedSet = new HashSet<string>(expectedHeaders, StringComparer.Ordinal);

        var missing = new List<string>();
        for (var i = 0; i < expectedCount; i++)
        {
            if (!actualSet.Contains(expectedHeaders[i]))
            {
                missing.Add(expectedHeaders[i]);
            }
        }

        var extra = new List<string>();
        for (var i = 0; i < actualCount; i++)
        {
            if (!expectedSet.Contains(actualHeaders[i]))
            {
                extra.Add(actualHeaders[i]);
            }
        }

        if (hasDuplicateActual || (missing.Count > 0 && extra.Count > 0))
        {
            return new SchemaHeaderDiff(HeaderDiffKind.Mismatched, missing, extra);
        }

        if (missing.Count == 0 && extra.Count == 0)
        {
            return new SchemaHeaderDiff(HeaderDiffKind.Reordered, Array.Empty<string>(), Array.Empty<string>());
        }

        if (missing.Count > 0)
        {
            return IsSubsequence(actualHeaders, actualCount, expectedHeaders)
                ? new SchemaHeaderDiff(HeaderDiffKind.MissingColumns, missing, Array.Empty<string>())
                : new SchemaHeaderDiff(HeaderDiffKind.Mismatched, missing, Array.Empty<string>());
        }

        return IsSubsequence(expectedHeaders, expectedCount, actualHeaders, actualCount)
            ? new SchemaHeaderDiff(HeaderDiffKind.ExtraColumns, Array.Empty<string>(), extra)
            : new SchemaHeaderDiff(HeaderDiffKind.Mismatched, Array.Empty<string>(), extra);
    }

    public static SchemaHeaderDiff Compare(TableData table, MasterSchema schema)
    {
        if (table == null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        var expected = new string[schema.Columns.Count];
        for (var i = 0; i < schema.Columns.Count; i++)
        {
            expected[i] = schema.Columns[i].Name;
        }

        return Compare(table.Headers, expected);
    }

    public override string ToString() =>
        Kind switch
        {
            HeaderDiffKind.ExactMatch => "Headers match.",
            HeaderDiffKind.MissingColumns => $"Missing columns: {string.Join(", ", MissingColumns)}",
            HeaderDiffKind.ExtraColumns => $"Extra columns: {string.Join(", ", ExtraColumns)}",
            HeaderDiffKind.Reordered => "Headers are reordered.",
            HeaderDiffKind.Mismatched => FormatMismatch(),
            _ => Kind.ToString(),
        };

    string FormatMismatch()
    {
        if (MissingColumns.Count > 0 && ExtraColumns.Count > 0)
        {
            return $"Header mismatch. Missing: [{string.Join(", ", MissingColumns)}], Extra: [{string.Join(", ", ExtraColumns)}].";
        }

        if (MissingColumns.Count > 0)
        {
            return $"Header mismatch. Missing: [{string.Join(", ", MissingColumns)}].";
        }

        if (ExtraColumns.Count > 0)
        {
            return $"Header mismatch. Extra: [{string.Join(", ", ExtraColumns)}].";
        }

        return "Headers do not match.";
    }

    static bool IsSubsequence(
        IReadOnlyList<string> needle,
        int needleCount,
        IReadOnlyList<string> haystack,
        int? haystackLimit = null
    )
    {
        var limit = haystackLimit ?? haystack.Count;
        var ni = 0;
        for (var hi = 0; hi < limit && ni < needleCount; hi++)
        {
            if (string.Equals(needle[ni], haystack[hi], StringComparison.Ordinal))
            {
                ni++;
            }
        }

        return ni == needleCount;
    }
}
