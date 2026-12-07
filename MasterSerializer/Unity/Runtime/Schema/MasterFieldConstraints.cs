using System.Collections.Generic;

namespace UnityKits.MasterSerializer.Schema;

public sealed record MasterFieldConstraints(
    bool IsRequired = false,
    double? MinValue = null,
    double? MaxValue = null,
    IReadOnlyList<string>? Choices = null,
    string? Pattern = null,
    string? ReferenceTable = null,
    string? ReferenceColumn = null
)
{
    public static MasterFieldConstraints None { get; } = new();
}
