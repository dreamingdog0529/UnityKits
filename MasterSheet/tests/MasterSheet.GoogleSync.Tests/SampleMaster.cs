using MasterMemory;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.GoogleSync.Tests;

public enum SampleType
{
    Unit,
    Magic,
}

[MemoryTable("SampleMaster")]
public partial class SampleMaster
{
    [PrimaryKey]
    [MasterDescription("Unique identifier for the sample", Example = "1")]
    public int Id { get; init; }

    [MasterDescription("Sample name", Example = "Slime")]
    public string Name { get; init; } = string.Empty;

    [SecondaryKey(0), NonUnique]
    [MasterDescription("Sample kind (Unit/Magic)", Example = "Unit")]
    public SampleType Type { get; init; }

    [MasterDescription("Sample cost", Example = "1")]
    public int Cost { get; init; }

    public static readonly string[] ColumnNames = { nameof(Id), nameof(Name), nameof(Type), nameof(Cost) };
}
