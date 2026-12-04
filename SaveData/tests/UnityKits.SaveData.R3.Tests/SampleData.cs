using MemoryPack;

namespace UnityKits.SaveData.R3.Tests;

[MemoryPackable]
public partial record SampleData([property: MemoryPackOrder(0)] string Id, [property: MemoryPackOrder(1)] int Value);
