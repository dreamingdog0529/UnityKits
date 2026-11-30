using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace MasterSheet.Core;

public sealed class MasterSchema
{
    public MasterSchema(
        string tableName,
        string? namespaceName,
        Type recordType,
        IReadOnlyList<MasterColumn> columns
    )
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentException("Table name must not be empty.", nameof(tableName));
        }

        TableName = tableName;
        NamespaceName = namespaceName;
        RecordType = recordType ?? throw new ArgumentNullException(nameof(recordType));
        Columns = columns ?? throw new ArgumentNullException(nameof(columns));
        if (Columns.Count == 0)
        {
            throw new ArgumentException(
                "Schema must contain at least one column.",
                nameof(columns)
            );
        }

        ColumnNames = Columns.Select(c => c.Name).ToList();
        HeaderLabels = Columns.Select(c => c.HeaderLabel).ToList();
        EnsureUniqueHeaderLabels(TableName, HeaderLabels, nameof(columns));
        Fingerprint = ComputeFingerprint(TableName, Columns);
    }

    public string TableName { get; }

    public string? NamespaceName { get; }

    public Type RecordType { get; }

    public IReadOnlyList<MasterColumn> Columns { get; }

    public IReadOnlyList<string> ColumnNames { get; }

    public IReadOnlyList<string> HeaderLabels { get; }

    public string Fingerprint { get; }

    public int? PrimaryKeyColumnIndex
    {
        get
        {
            for (var i = 0; i < Columns.Count; i++)
            {
                if (Columns[i].IsPrimaryKey)
                {
                    return i;
                }
            }

            return null;
        }
    }

    public MasterColumn this[string columnName]
    {
        get
        {
            foreach (var column in Columns)
            {
                if (column.Name == columnName)
                {
                    return column;
                }
            }

            throw new KeyNotFoundException(
                $"Column '{columnName}' was not found on schema '{TableName}'."
            );
        }
    }

    public IReadOnlyList<MasterFieldMetadata> ToFieldMetadata() =>
        Columns.Select(c => c.ToMetadata()).ToList();

    static void EnsureUniqueHeaderLabels(
        string tableName,
        IReadOnlyList<string> headerLabels,
        string paramName
    )
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var label in headerLabels)
        {
            if (!seen.Add(label))
            {
                throw new ArgumentException(
                    $"Duplicate sheet header label '{label}' on schema '{tableName}'. "
                        + "Each [MasterDescription] must be unique (or leave it empty to fall back to the C# field name).",
                    paramName
                );
            }
        }
    }

    static string ComputeFingerprint(string tableName, IReadOnlyList<MasterColumn> columns)
    {
        var sb = new StringBuilder();
        sb.Append(tableName);
        foreach (var column in columns)
        {
            sb.Append('|');
            sb.Append(column.Name);
            sb.Append(':');
            sb.Append(column.ClrType.FullName);
            sb.Append(':');
            sb.Append(column.IsPrimaryKey ? 'P' : '-');
            sb.Append(column.IsSecondaryKey ? 'S' : '-');
            if (column.Validation != null)
            {
                foreach (var source in column.Validation.Sources)
                {
                    sb.Append('#');
                    sb.Append(source.Kind);
                    if (source.Min is { } min)
                    {
                        sb.Append(min);
                    }

                    if (source.Max is { } max)
                    {
                        sb.Append(max);
                    }

                    if (source.Pattern != null)
                    {
                        sb.Append(source.Pattern);
                    }

                    if (source.Choices != null)
                    {
                        sb.Append(string.Join(",", source.Choices));
                    }
                }
            }
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        byte[] hash;
        using (var sha = SHA256.Create())
        {
            hash = sha.ComputeHash(bytes);
        }

        var hex = new StringBuilder(16);
        for (var i = 0; i < 8; i++)
        {
            hex.Append(hash[i].ToString("x2"));
        }

        return hex.ToString();
    }
}
