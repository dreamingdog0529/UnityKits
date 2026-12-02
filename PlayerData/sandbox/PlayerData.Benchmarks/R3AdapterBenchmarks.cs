using BenchmarkDotNet.Attributes;
using R3;
using UnityKits.PlayerData.Documents;

namespace UnityKits.PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 3, warmupCount: 5, iterationCount: 10)]
public class R3AdapterBenchmarks
{
    private DocStore<PlayerProfile> _store = null!;
    private BagStore<string, InventoryItem> _collection = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _store = new DocStore<PlayerProfile>(() => new PlayerProfile(1, "Hero", 0));
        _collection = new BagStore<string, InventoryItem>(i => i.ItemId);
    }

    [Benchmark(Baseline = true)]
    public void DocumentSubscribeUnsubscribe()
    {
        using var subscription = _store.AsObservable(replayCurrent: false).Subscribe(_ => { });
    }

    [Benchmark]
    public void DocumentChangeSubscribeUnsubscribe()
    {
        using var subscription = _store.AsChangeObservable(replayCurrent: false).Subscribe(_ => { });
    }

    [Benchmark]
    public void CollectionSubscribeUnsubscribe()
    {
        using var subscription = _collection.AsObservable().Subscribe(_ => { });
    }
}
