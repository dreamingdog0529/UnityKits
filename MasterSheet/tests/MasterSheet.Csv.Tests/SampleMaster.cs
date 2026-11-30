using MasterMemory;
using MasterSheet.Core;
using MessagePack;

namespace MasterSheet.Csv.Tests;

[MemoryTable("sample_master"), MessagePackObject(true)]
public record SampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Name { get; init; } = string.Empty;

    public int Value { get; init; }
}
