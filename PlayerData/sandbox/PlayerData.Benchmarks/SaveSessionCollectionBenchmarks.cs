using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Benchmarks;

// launchCount は 1 ではなく 3 を使う。200項目の書き込み経路では 1 だと平均が大きく振れ、きれいな実行同士でも順位が逆転したため。プロセスを複数回起動して平均を取り、ばらつきをならす
[MemoryDiagnoser]
[SimpleJob(launchCount: 3, warmupCount: 3, iterationCount: 5)]
public class SaveSessionCollectionBenchmarks : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await _session50.DisposeAsync();
        await _session200.DisposeAsync();
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public async Task GlobalCleanup() => await DisposeAsync();

    private const int SeedCountSmall = 50;
    private const int SeedCountLarge = 200;

    private BenchmarkSaveSession _session50 = null!;
    private IBag<string, InventoryItem> _items50 = null!;
    private int _counter50;

    private BenchmarkSaveSession _session200 = null!;
    private IBag<string, InventoryItem> _items200 = null!;
    private int _counter200;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _session50 = new BenchmarkSaveSession(new InMemorySaveBackend());
        _items50 = _session50.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        for (var i = 0; i < SeedCountSmall; i++)
            _items50.Upsert(new InventoryItem("item" + i, i));

        _session200 = new BenchmarkSaveSession(new InMemorySaveBackend());
        _items200 = _session200.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        for (var i = 0; i < SeedCountLarge; i++)
            _items200.Upsert(new InventoryItem("item" + i, i));
    }

    [Benchmark(Baseline = true)]
    public async System.Threading.Tasks.Task CommitAsync_DirtyCollection_Seed50()
    {
        _items50.Upsert(new InventoryItem("item0", ++_counter50));
        await _session50.CommitAsync();
    }

    [Benchmark]
    public async System.Threading.Tasks.Task CommitAsync_DirtyCollection_Seed200()
    {
        _items200.Upsert(new InventoryItem("item0", ++_counter200));
        await _session200.CommitAsync();
    }
}
