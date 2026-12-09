using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Benchmarks;

[MemoryDiagnoser]
[DisassemblyDiagnoser(maxDepth: 3, printSource: true)]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 5)]
public class ZeroAllocationBenchmarks : IAsyncDisposable
{
    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        await _cleanSession.DisposeAsync();
    }

    // BenchmarkDotNet はベンチマークインスタンスの Dispose を呼ばないため、後片付けは GlobalCleanup から行う
    [GlobalCleanup]
    public async Task GlobalCleanup() => await DisposeAsync();

    private BenchmarkSaveSession _session = null!;
    private IDoc<PlayerProfile> _profile = null!;
    private IBag<string, InventoryItem> _items = null!;

    private PlayerProfile _profileA = null!;
    private PlayerProfile _profileB = null!;
    private InventoryItem _itemA = null!;
    private InventoryItem _itemB = null!;
    private int _flip;

    private BenchmarkSaveSession _cleanSession = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _session = new BenchmarkSaveSession(new InMemorySaveBackend());
        _session.DirtyChanged += static _ => { };
        _profile = _session.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        _profile.Changed += static _ => { };
        _items = _session.AddCollection<string, InventoryItem>("items", i => i.ItemId);
        _items.Changed += static _ => { };

        _profileA = new PlayerProfile(1, "Hero", 100);
        _profileB = new PlayerProfile(1, "Hero", 200);
        _itemA = new InventoryItem("item0", 1);
        _itemB = new InventoryItem("item0", 2);
        _items.Upsert(_itemA);
        _items.Upsert(new InventoryItem("item1", 1));

        _cleanSession = new BenchmarkSaveSession(new InMemorySaveBackend());
        var cleanProfile = _cleanSession.AddDocument("profile", () => new PlayerProfile(1, "Hero", 0));
        cleanProfile.Replace(new PlayerProfile(1, "Hero", 1));
        _cleanSession.CommitAsync().AsTask().GetAwaiter().GetResult();
    }

    [Benchmark(Baseline = true)]
    public PlayerProfile DocumentReplace()
    {
        return _profile.Replace((++_flip & 1) == 0 ? _profileA : _profileB);
    }

    [Benchmark]
    public InventoryItem CollectionUpsert_ExistingKey()
    {
        return _items.Upsert((++_flip & 1) == 0 ? _itemA : _itemB);
    }

    [Benchmark]
    public bool CollectionTryUpdate_ExistingKey()
    {
        return _items.TryUpdate(
            "item0",
            (++_flip & 1) == 0 ? _itemA : _itemB,
            static (replacement, _) => replacement,
            out _
        );
    }

    [Benchmark]
    public InventoryItem CollectionGetOrAdd_ExistingKey()
    {
        return _items.GetOrAdd("item1", static id => new InventoryItem(id, 1));
    }

    [Benchmark]
    public PlayerProfile DocumentValue_Read()
    {
        return _profile.Value;
    }

    [Benchmark]
    public bool CollectionTryGetValue()
    {
        return _items.TryGetValue("item1", out _);
    }

    [Benchmark]
    public bool SessionIsDirty()
    {
        return _session.IsDirty;
    }

    [Benchmark]
    public async System.Threading.Tasks.Task CommitAsync_CleanNoOp()
    {
        await _cleanSession.CommitAsync();
    }
}
