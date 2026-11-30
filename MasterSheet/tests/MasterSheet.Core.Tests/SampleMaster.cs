using MasterMemory;
using MessagePack;

namespace MasterSheet.Core.Tests;

[MemoryTable("sample_master"), MessagePackObject(true)]
public record SampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    public string Name { get; init; } = string.Empty;

    public int Value { get; init; }
}
