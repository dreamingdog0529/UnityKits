using System;
using MasterMemory;

namespace UnityKits.MasterSerializer.GoogleSheets.Tests;

public enum SampleType
{
    Unit,
    Magic,
}

[MemoryTable("SampleMaster")]
public sealed partial class SampleMaster
{
    [PrimaryKey]
    [MasterDescription("Unique identifier for the sample", Example = "1")]
    public int Id { get; init; }

    [MasterRequired]
    [MasterDescription("Sample name", Example = "Slime")]
    public string Name { get; init; } = string.Empty;

    [MasterDescription("Sample kind", Example = "Unit")]
    public SampleType Type { get; init; }

    [MasterRange(0, 100)]
    [MasterDescription("Sample cost", Example = "1")]
    public int Cost { get; init; }
}

[MemoryTable("EventMaster")]
public sealed partial record EventMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    public DateTime StartAt { get; init; }
}
