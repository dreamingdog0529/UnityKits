using MasterMemory;
using UnityKits.MasterSerializer;

namespace UnityKits.MasterSerializer.Samples.CsvQuickstart;

[MemoryTable("item_master")]
public sealed partial record ItemMaster
{
    [PrimaryKey]
    [MasterDescription("Unique item id", Example = "1001")]
    public int Id { get; init; }

    [MasterRequired]
    [MasterDescription("Display name", Example = "Potion")]
    public string Name { get; init; } = string.Empty;

    [MasterRange(0, 999_999)]
    [MasterDescription("Price in gold", Example = "100")]
    public int Price { get; init; }

    [MasterChoices("Consumable", "Equipment", "Material")]
    [MasterDescription("Item category", Example = "Consumable")]
    public string Category { get; init; } = "Consumable";
}
