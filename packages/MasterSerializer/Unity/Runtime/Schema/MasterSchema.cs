using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace UnityKits.MasterSerializer.Schema;

public sealed class MasterSchema
{
    readonly Dictionary<string, int> _columnIndexByName;

    public MasterSchema(string tableName, string primaryKeyColumn, IReadOnlyList<MasterColumn> columns)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentException("Table name must not be empty.", nameof(tableName));
        }

        if (string.IsNullOrWhiteSpace(primaryKeyColumn))
        {
            throw new ArgumentException("Primary key column name must not be empty.", nameof(primaryKeyColumn));
        }

        Columns = columns ?? throw new ArgumentNullException(nameof(columns));
        if (Columns.Count == 0)
        {
            throw new ArgumentException("Schema must contain at least one column.", nameof(columns));
        }

        _columnIndexByName = new Dictionary<string, int>(Columns.Count, StringComparer.Ordinal);
        for (var i = 0; i < Columns.Count; i++)
        {
            var column = Columns[i]
                ?? throw new ArgumentException("Schema columns must not contain null entries.", nameof(columns));
            if (_columnIndexByName.ContainsKey(column.Name))
            {
                throw new ArgumentException(
                    $"Duplicate column name '{column.Name}' in table '{tableName}'.",
                    nameof(columns)
                );
            }

            _columnIndexByName[column.Name] = i;
        }

        if (!_columnIndexByName.TryGetValue(primaryKeyColumn, out var pkIndex))
        {
            throw new ArgumentException(
                $"Primary key column '{primaryKeyColumn}' was not found in table '{tableName}'.",
                nameof(primaryKeyColumn)
            );
        }

        TableName = tableName;
        PrimaryKeyColumn = primaryKeyColumn;
        PrimaryKeyColumnIndex = pkIndex;
    }

    public string TableName { get; }

    public string PrimaryKeyColumn { get; }

    public IReadOnlyList<MasterColumn> Columns { get; }

    internal int PrimaryKeyColumnIndex { get; }

    public MasterColumn this[string columnName]
    {
        get
        {
            if (TryGetColumn(columnName, out var column))
            {
                return column;
            }

            throw new KeyNotFoundException($"Column '{columnName}' was not found on schema '{TableName}'.");
        }
    }

    public bool TryGetColumn(string columnName, [NotNullWhen(true)] out MasterColumn? column)
    {
        if (columnName != null && _columnIndexByName.TryGetValue(columnName, out var index))
        {
            column = Columns[index];
            return true;
        }

        column = null;
        return false;
    }

    public int IndexOfColumn(string columnName)
    {
        if (columnName != null && _columnIndexByName.TryGetValue(columnName, out var index))
        {
            return index;
        }

        return -1;
    }
}
