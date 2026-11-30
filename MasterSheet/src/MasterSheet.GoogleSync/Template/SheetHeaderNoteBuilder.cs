using System.Collections.Generic;
using System.Linq;
using MasterSheet.Core;

namespace MasterSheet.GoogleSync;

public static class SheetHeaderNoteBuilder
{
    public static string BuildHeaderNote(MasterFieldMetadata field)
    {
        var lines = new List<string>
        {
            $"Field: {field.Name}",
        };

        if (!string.IsNullOrEmpty(field.Example))
        {
            lines.Add($"Example: {field.Example}");
        }

        if (field.IsPrimaryKey)
        {
            lines.Add("Key: Primary");
        }
        else if (field.IsSecondaryKey)
        {
            lines.Add("Key: Secondary");
        }

        lines.Add($"Type: {field.TypeLabel}");

        return string.Join("\n", lines);
    }

    public static IReadOnlyList<string> BuildHeaderNotes(MasterSchema schema)
        => schema.ToFieldMetadata().Select(BuildHeaderNote).ToList();

    public static IReadOnlyList<string> BuildHeaderNotes(IReadOnlyList<MasterFieldMetadata> metadata)
        => metadata.Select(BuildHeaderNote).ToList();
}
