using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 5)]
public class SaveSessionBenchmarks : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await _dirtySession.DisposeAsync();
        await _cleanSession.DisposeAsync();
        await _nullBackendSession.DisposeAsync();
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public async Task GlobalCleanup() => await DisposeAsync();

    private const int SeedCount = 50;

    private BenchmarkSaveSession _dirtySession = null!;
    private IDoc<PlayerProfile> _dirtyProfile = null!;
    private int _counter;

    private BenchmarkSaveSession _cleanSession = null!;

    private BenchmarkSaveSession _nullBackendSession = null!;
    private IDoc<PlayerProfile> _nullBackendProfile = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _dirtySession = new BenchmarkSaveSession(new InMemorySaveBackend());
        _dirtyProfile = _dirtySession.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        var dirtyItems = _dirtySession.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        for (var i = 0; i < SeedCount; i++)
            dirtyItems.Upsert(new InventoryItem("item" + i, i));

        _cleanSession = new BenchmarkSaveSession(new InMemorySaveBackend());
        var cleanProfile = _cleanSession.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        var cleanItems = _cleanSession.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        for (var i = 0; i < SeedCount; i++)
            cleanItems.Upsert(new InventoryItem("item" + i, i));
        _cleanSession.CommitAsync().AsTask().GetAwaiter().GetResult();
        _ = cleanProfile;

        _nullBackendSession = new BenchmarkSaveSession(new NullSaveBackend());
        _nullBackendProfile = _nullBackendSession.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        var nullItems = _nullBackendSession.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        for (var i = 0; i < SeedCount; i++)
            nullItems.Upsert(new InventoryItem("item" + i, i));
        _nullBackendSession.CommitAsync().AsTask().GetAwaiter().GetResult();
    }

    [Benchmark(Baseline = true)]
    public async System.Threading.Tasks.Task CommitAsync_Dirty()
    {
        _dirtyProfile.Replace(_dirtyProfile.Value with { Gold = ++_counter });
        await _dirtySession.CommitAsync();
    }

    [Benchmark]
    public async System.Threading.Tasks.Task CommitAsync_NoOp()
    {
        await _cleanSession.CommitAsync();
    }

    [Benchmark]
    public async System.Threading.Tasks.Task CommitAsync_Dirty_NullBackend()
    {
        _nullBackendProfile.Replace(_nullBackendProfile.Value with { Gold = ++_counter });
        await _nullBackendSession.CommitAsync();
    }
}
