using System;
using System.Collections.Generic;
using MasterMemory;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer;

internal interface IParsedTable
{
    string TableName { get; }

    int RowCount { get; }

    void AppendTo(DatabaseBuilderBase builder);
}

internal interface IMasterTableBinding
{
    MasterSchema Schema { get; }

    IParsedTable ParseAndValidate(TableData table, List<ValidationProblem> problems);
}

internal sealed class ParsedTable<TBuilder, TRow> : IParsedTable
    where TBuilder : DatabaseBuilderBase
{
    readonly List<TRow> _rows;
    readonly Action<TBuilder, IReadOnlyList<TRow>> _append;

    public ParsedTable(string tableName, List<TRow> rows, Action<TBuilder, IReadOnlyList<TRow>> append)
    {
        TableName = tableName;
        _rows = rows;
        _append = append;
    }

    public string TableName { get; }

    public int RowCount => _rows.Count;

    public void AppendTo(DatabaseBuilderBase builder) => _append((TBuilder)builder, _rows);
}

internal sealed class MasterTableBinding<TBuilder, TRow> : IMasterTableBinding
    where TBuilder : DatabaseBuilderBase
{
    readonly MasterTableDefinition<TRow> _definition;
    readonly Action<TBuilder, IReadOnlyList<TRow>> _append;

    public MasterTableBinding(MasterTableDefinition<TRow> definition, Action<TBuilder, IReadOnlyList<TRow>> append)
    {
        _definition = definition ?? throw new ArgumentNullException(nameof(definition));
        _append = append ?? throw new ArgumentNullException(nameof(append));
    }

    public MasterSchema Schema => _definition.Schema;

    public IParsedTable ParseAndValidate(TableData table, List<ValidationProblem> problems)
    {
        if (!MasterImport.ValidateHeaders(Schema, table, problems))
        {
            return new ParsedTable<TBuilder, TRow>(Schema.TableName, new List<TRow>(0), _append);
        }

        var sourceRows = table.Rows;
        var parsedRows = new List<TRow>(sourceRows.Count);
        for (var i = 0; i < sourceRows.Count; i++)
        {
            var row = sourceRows[i];
            if (_definition.TryParseRow(in row, out var value, problems))
            {
                parsedRows.Add(value);
            }
        }

        MasterImport.ValidatePrimaryKeyUniqueness(Schema, table, problems);
        return new ParsedTable<TBuilder, TRow>(Schema.TableName, parsedRows, _append);
    }
}
