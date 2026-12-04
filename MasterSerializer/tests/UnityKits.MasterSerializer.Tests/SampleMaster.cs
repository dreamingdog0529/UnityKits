using System;
using MasterMemory;

namespace UnityKits.MasterSerializer.Tests;

public enum ItemRarity
{
    Common,
    Rare,
    Epic,
}

[MemoryTable("sample_master")]
public sealed partial record SampleMaster
{
    [PrimaryKey]
    [MasterDescription("Unique id", Example = "1")]
    public int Id { get; init; }

    [MasterRequired]
    [MasterDescription("Display name", Example = "Alpha")]
    public string Name { get; init; } = string.Empty;

    [MasterRange(0, 1000)]
    public int Value { get; init; }
}

[MemoryTable("rich_master")]
public sealed partial record RichMaster
{
    [PrimaryKey]
    public int Id { get; init; }

    [MasterRequired, MasterPattern("^[A-Z]{2}-[0-9]{3}$")]
    public string Code { get; init; } = string.Empty;

    [MasterChoices("Alpha", "Beta", "Gamma")]
    public string Category { get; init; } = "Alpha";

    public ItemRarity Rarity { get; init; }

    public bool IsEnabled { get; init; }

    public decimal Price { get; init; }

    public DateTime ReleasedAt { get; init; }

    public int? OptionalBonus { get; init; }

    public string[] Tags { get; init; } = Array.Empty<string>();

    public int[] Levels { get; init; } = Array.Empty<int>();
}
