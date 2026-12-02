using BenchmarkDotNet.Attributes;
using UnityKits.PlayerData.Documents;

namespace UnityKits.PlayerData.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(launchCount: 1, warmupCount: 3, iterationCount: 5)]
public class DocStoreBenchmarks
{
    private const int GoldGain = 10;

    private DocStore<PlayerProfile> _store = null!;
    private PlayerProfile _replacement = null!;

    private DocStore<PlayerProfile> _cleanStore = null!;
    private DocStore<PlayerProfile> _dirtyStore = null!;

    [GlobalSetup]
    public void GlobalSetup()
    {
        _store = new DocStore<PlayerProfile>(() => new PlayerProfile(1, "Hero", 0));
        _replacement = new PlayerProfile(2, "Hero", 100);

        _cleanStore = new DocStore<PlayerProfile>(() => new PlayerProfile(1, "Hero", 0));

        _dirtyStore = new DocStore<PlayerProfile>(() => new PlayerProfile(1, "Hero", 0));
        _dirtyStore.Replace(new PlayerProfile(1, "Hero", 1));
    }

    [Benchmark(Baseline = true)]
    public PlayerProfile Update_ClosureCapture()
    {
        var gain = GoldGain;
        return _store.Update(current => current with { Gold = current.Gold + gain });
    }

    [Benchmark]
    public PlayerProfile Update_WithState()
    {
        return _store.Update(GoldGain, static (gain, current) => current with { Gold = current.Gold + gain });
    }

    [Benchmark]
    public PlayerProfile Update_WithState_UpdaterAllocatesNothing()
    {
        return _store.Update(_replacement, static (value, _) => value);
    }

    [Benchmark]
    public PlayerProfile Replace_OldPattern_ClosureCapture()
    {
        var value = _replacement;
        return _store.Update(current => value);
    }

    [Benchmark]
    public PlayerProfile Replace_New()
    {
        return _store.Replace(_replacement);
    }

    [Benchmark]
    public PlayerProfile Value_Read()
    {
        return _store.Value;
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
