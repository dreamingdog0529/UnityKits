using MasterMemory;

namespace UnityKits.MasterSerializer.Csv.Tests;

[MemoryTable("sample_master")]
public sealed partial record SampleMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired]
    public string Name { get; init; } = string.Empty;

    public int Value { get; init; }
}
