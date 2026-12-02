using MasterMemory;
using MessagePack;
using UnityKits.MasterSheet.Core;

namespace UnityKits.MasterSheet.Csv.Tests;

[MemoryTable("sample_master"), MessagePackObject(true)]
public record SampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Name { get; init; } = string.Empty;

    public int Value { get; init; }
}
