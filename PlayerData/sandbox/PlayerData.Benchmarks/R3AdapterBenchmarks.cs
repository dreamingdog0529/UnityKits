using BenchmarkDotNet.Attributes;
using PlayerData.Documents;
using PlayerData.R3;
using R3;

namespace PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 3, warmupCount: 5, iterationCount: 10)]
public class R3AdapterBenchmarks
{
    private DocumentStore<PlayerProfile> _store = null!;
    private KeyedDocumentStore<string, InventoryItem> _collection = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _store = new DocumentStore<PlayerProfile>(() => new PlayerProfile(1, "Hero", 0));
        _collection = new KeyedDocumentStore<string, InventoryItem>(i => i.ItemId);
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
