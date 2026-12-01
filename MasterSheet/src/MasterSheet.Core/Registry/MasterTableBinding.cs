using System;
using System.Collections.Generic;
using MasterMemory;

namespace MasterSheet.Core;

public sealed class MasterTableBinding
{
    readonly Action<DatabaseBuilderBase, IReadOnlyList<object>> _appendRecords;
    readonly Func<SheetTable, bool, ObjectImportResult> _tryImport;

    public MasterTableBinding(
        MasterSchema schema,
        Action<DatabaseBuilderBase, IReadOnlyList<object>> appendRecords
    )
        : this(schema, appendRecords, static (_, _) =>
            throw new InvalidOperationException(
                "This binding has no import path. Use MasterTableBinding.Create with TryParseSheetRow (generated *Sheet.TryParseRow)."
            )
        ) { }

    public MasterTableBinding(
        MasterSchema schema,
        Action<DatabaseBuilderBase, IReadOnlyList<object>> appendRecords,
        Func<SheetTable, bool, ObjectImportResult> tryImport
    )
    {
        Schema = schema ?? throw new ArgumentNullException(nameof(schema));
        this._appendRecords = appendRecords
            ?? throw new ArgumentNullException(nameof(appendRecords));
        this._tryImport = tryImport ?? throw new ArgumentNullException(nameof(tryImport));
    }

    public MasterSchema Schema { get; }

    public void Append(DatabaseBuilderBase builder, IReadOnlyList<object> records) =>
        _appendRecords(builder, records);

    public ObjectImportResult TryImport(SheetTable table, bool validateHeaders = true) =>
        _tryImport(table, validateHeaders);

    public static MasterTableBinding Create<T>(
        MasterSchema schema,
        Action<DatabaseBuilderBase, IReadOnlyList<T>> append,
        TryParseSheetRow<T> tryParseRow
    )
        where T : class
    {
        if (schema == null)
        {
            throw new ArgumentNullException(nameof(schema));
        }

        if (append == null)
        {
            throw new ArgumentNullException(nameof(append));
        }

        if (tryParseRow == null)
        {
            throw new ArgumentNullException(nameof(tryParseRow));
        }

        return CreateCore(schema, append, tryParseRow);
    }

    public static MasterTableBinding CreateWithReflection<T>(
        MasterSchema? schema,
        Action<DatabaseBuilderBase, IReadOnlyList<T>> append
    )
        where T : class
    {
        if (append == null)
        {
            throw new ArgumentNullException(nameof(append));
        }

        schema ??= MasterSchemaFactory.FromRecordType<T>();
        var closedSchema = schema;
        TryParseSheetRow<T> parser = (SheetRow row, out T? record, out ValidationReport report) =>
            MasterRowParser.TryParseRow(closedSchema, row, out record, out report);

        return CreateCore(closedSchema, append, parser);
    }

    static MasterTableBinding CreateCore<T>(
        MasterSchema schema,
        Action<DatabaseBuilderBase, IReadOnlyList<T>> append,
        TryParseSheetRow<T> tryParseRow
    )
        where T : class
    {
        return new MasterTableBinding(
            schema,
            (builder, records) =>
            {
                var typed = new T[records.Count];
                for (var i = 0; i < records.Count; i++)
                {
                    typed[i] = (T)records[i];
                }

                append(builder, typed);
            },
            (table, validateHeaders) =>
            {
                var result = MasterImport.TryParseAll(schema, table, tryParseRow, validateHeaders);
                var list = new List<object>(result.Records.Count);
                foreach (var item in result.Records)
                {
                    if (item != null)
                    {
                        list.Add(item);
                    }
                }

                return new ObjectImportResult(list, result.Report);
            }
        );
    }
}

public sealed class ObjectImportResult
{
    public ObjectImportResult(IReadOnlyList<object> records, ValidationReport report)
    {
        Records = records ?? throw new ArgumentNullException(nameof(records));
        Report = report ?? throw new ArgumentNullException(nameof(report));
    }

    public IReadOnlyList<object> Records { get; }

    public ValidationReport Report { get; }

    public bool IsValid => Report.IsValid;
}
