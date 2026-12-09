using BenchmarkDotNet.Attributes;
using UnityKits.SaveData.Documents;

namespace UnityKits.SaveData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 5)]
public class BagStoreBenchmarks
{
    private const int SeedCount = 200;
    private const int Amount = 3;

    private BagStore<string, InventoryItem> _store = null!;

    private BagStore<string, InventoryItem> _cleanStore = null!;
    private BagStore<string, InventoryItem> _dirtyStore = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _store = new BagStore<string, InventoryItem>(i => i.ItemId);
        for (var i = 0; i < SeedCount; i++)
            _store.Upsert(new InventoryItem("item" + i, 0));

        _cleanStore = new BagStore<string, InventoryItem>(i => i.ItemId);
        _cleanStore.Upsert(new InventoryItem("item0", 0));
        _cleanStore.MarkClean();

        _dirtyStore = new BagStore<string, InventoryItem>(i => i.ItemId);
        _dirtyStore.Upsert(new InventoryItem("item0", 1));
    }

    [Benchmark(Baseline = true)]
    public InventoryItem TryUpdate_ClosureCapture()
    {
        var amount = Amount;
        _store.TryUpdate("item0", existing => existing with { Count = existing.Count + amount }, out var updated);
        return updated;
    }

    [Benchmark]
    public InventoryItem TryUpdate_WithState()
    {
        _store.TryUpdate(
            "item0",
            Amount,
            static (amount, existing) => existing with { Count = existing.Count + amount },
            out var updated
        );
        return updated;
    }

    [Benchmark]
    public InventoryItem GetOrAdd_ExistingKey_ClosureCapture()
    {
        var seed = Amount;
        return _store.GetOrAdd("item1", id => new InventoryItem(id, seed));
    }

    [Benchmark]
    public InventoryItem GetOrAdd_ExistingKey_WithState()
    {
        return _store.GetOrAdd("item1", Amount, static (id, seed) => new InventoryItem(id, seed));
    }

    // ImmutableDictionary.SetItem は書き込みのたびに O(log n) のノードを確保する。ロックなしで済ませるために受け入れたトレードオフで、今回の変更で変えるものではない
    [Benchmark]
    public InventoryItem Upsert_ExistingKey()
    {
        return _store.Upsert(new InventoryItem("item2", 1));
    }

    [Benchmark]
    public bool TryGetValue_ExistingKey()
    {
        return _store.TryGetValue("item3", out _);
    }

    [Benchmark]
    public bool IsDirty_Clean()
    {
        return _cleanStore.IsDirty;
    }

    [Benchmark]
    public bool IsDirty_Dirty()
    {
        return _dirtyStore.IsDirty;
    }
}
