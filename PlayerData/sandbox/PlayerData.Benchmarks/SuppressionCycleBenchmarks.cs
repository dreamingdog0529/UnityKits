using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using R3;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 3, warmupCount: 5, iterationCount: 10)]
public class SuppressionCycleBenchmarks : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public async Task GlobalCleanup() => await DisposeAsync();

    private const int BurstSize = 8;

    private BenchmarkSaveSession _session = null!;
    private IBag<string, InventoryItem> _items = null!;
    private InventoryItem _itemA = null!;
    private InventoryItem _itemB = null!;
    private int _flip;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _session = new BenchmarkSaveSession(new NullSaveBackend());
        _session.DirtyChanged.Subscribe(static _ => { });
        _items = _session.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        _items.Changed.Subscribe(static _ => { });
        _itemA = new InventoryItem("item0", 1);
        _itemB = new InventoryItem("item0", 2);
        _items.Upsert(_itemA);
    }

    [Benchmark(Baseline = true)]
    public void SuppressAndFlush_Empty()
    {
        using (_session.SuppressNotifications()) { }
    }

    [Benchmark]
    public void SuppressAndFlush_CollectionBurst()
    {
        using (_session.SuppressNotifications())
        {
            for (var i = 0; i < BurstSize; i++)
                _items.Upsert((++_flip & 1) == 0 ? _itemA : _itemB);
        }
    }
}
