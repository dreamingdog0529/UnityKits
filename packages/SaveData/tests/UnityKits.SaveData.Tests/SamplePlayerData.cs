using MemoryPack;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Tests;

[MemoryPackable(GenerateType.VersionTolerant)]
public partial record SamplePlayerData(
    [property: MemoryPackOrder(0)] int Level,
    [property: MemoryPackOrder(1)] string Name
);

[MemoryPackable(GenerateType.VersionTolerant)]
public partial record SampleItem(
    [property: MemoryPackOrder(0)] string ItemId,
    [property: MemoryPackOrder(1)] int Count
);

[MemoryPackable(GenerateType.VersionTolerant)]
public partial record GuardedPlayerData([property: MemoryPackOrder(0)] int Value) : IValidatable
{
    public void Validate()
    {
        if (Value < 0)
            throw new SaveValidationException("Value must be non-negative.");
    }
}
