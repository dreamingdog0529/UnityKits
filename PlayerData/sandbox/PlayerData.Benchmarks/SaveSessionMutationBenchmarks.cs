using System;
using R3;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 3, warmupCount: 5, iterationCount: 10)]
public class SaveSessionMutationBenchmarks : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        await _suppressedSession.DisposeAsync();
    }

    private BenchmarkSaveSession _session = null!;
    private IDoc<PlayerProfile> _profile = null!;
    private IBag<string, InventoryItem> _items = null!;
    private int _counter;

    private BenchmarkSaveSession _suppressedSession = null!;
    private IDoc<PlayerProfile> _suppressedProfile = null!;
    private IBag<string, InventoryItem> _suppressedItems = null!;
    private SuppressionScope _suppressScope;
    private int _suppressedCounter;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _session = new BenchmarkSaveSession(new InMemorySaveBackend());
        _session.DirtyChanged.Subscribe(static _ => { });
        _profile = _session.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        _items = _session.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        _items.Upsert(new InventoryItem("item0", 0));

        _suppressedSession = new BenchmarkSaveSession(new InMemorySaveBackend());
        _suppressedSession.DirtyChanged.Subscribe(static _ => { });
        _suppressedProfile = _suppressedSession.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        _suppressedItems = _suppressedSession.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        _suppressedItems.Upsert(new InventoryItem("item0", 0));
        _suppressScope = _suppressedSession.SuppressNotifications();
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public async Task GlobalCleanup()
    {
        _suppressScope.Dispose();
        await DisposeAsync();
    }

    [Benchmark(Baseline = true)]
    public void DocumentUpdate_Unsuppressed()
    {
        _profile.Replace(_profile.Value with { Gold = ++_counter });
    }

    [Benchmark]
    public void CollectionUpsert_Unsuppressed()
    {
        _items.Upsert(new InventoryItem("item0", ++_counter));
    }

    [Benchmark]
    public void DocumentUpdate_Suppressed()
    {
        _suppressedProfile.Replace(_suppressedProfile.Value with { Gold = ++_suppressedCounter });
    }

    [Benchmark]
    public void CollectionUpsert_Suppressed()
    {
        _suppressedItems.Upsert(new InventoryItem("item0", ++_suppressedCounter));
    }
}
