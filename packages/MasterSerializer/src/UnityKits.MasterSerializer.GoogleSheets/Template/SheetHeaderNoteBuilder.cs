using System.Collections.Generic;
using UnityKits.MasterSerializer.Schema;

namespace UnityKits.MasterSerializer.GoogleSheets;

internal static class SheetHeaderNoteBuilder
{
    public static string BuildHeaderNote(MasterColumn column)
    {
        var lines = new List<string> { $"Field: {column.Name}" };

        if (!string.IsNullOrEmpty(column.Description))
        {
            lines.Add($"Description: {column.Description}");
        }

        if (!string.IsNullOrEmpty(column.Example))
        {
            lines.Add($"Example: {column.Example}");
        }

        if (column.IsPrimaryKey)
        {
            lines.Add("Key: Primary");
        }

        lines.Add($"Type: {FormatTypeLabel(column)}");

        if (!string.IsNullOrEmpty(column.Hint))
        {
            lines.Add($"Hint: {column.Hint}");
        }

        return string.Join("\n", lines);
    }

    public static IReadOnlyList<string> BuildHeaderNotes(IReadOnlyList<MasterColumn> columns)
    {
        var notes = new string[columns.Count];
        for (var i = 0; i < columns.Count; i++)
        {
            notes[i] = BuildHeaderNote(columns[i]);
        }

        return notes;
    }

    static string FormatTypeLabel(MasterColumn column)
    {
        var baseLabel = column.ValueType switch
        {
            MasterValueType.Enum when column.EnumValues is { Count: > 0 } =>
                $"Enum ({string.Join("/", column.EnumValues)})",
            MasterValueType.String => "string",
            MasterValueType.Int32 => "int",
            MasterValueType.Int64 => "long",
            MasterValueType.Single => "float",
            MasterValueType.Double => "double",
            MasterValueType.Decimal => "decimal",
            MasterValueType.Boolean => "bool",
            MasterValueType.DateTime => "DateTime",
            MasterValueType.StringArray => "string[]",
            MasterValueType.Int32Array => "int[]",
            _ => column.ValueType.ToString(),
        };

        return column.IsNullable ? baseLabel + "?" : baseLabel;
    }
}
