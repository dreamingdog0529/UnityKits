using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.MasterSerializer.R3.Tests;

public sealed class MasterDataR3ExtensionsTests
{
    static readonly bool[] _expectedFalseTrueFalse = { false, true, false };
    static readonly bool[] _expectedTrueFalseTrue = { true, false, true };
    static readonly bool[] _expectedTrueOnly = { true };
    static readonly bool[] _expectedTrueFalse = { true, false };
    static readonly string[] _expectedFirstOnly = { "first" };
    static readonly string[] _expectedV1V2 = { "v1", "v2" };
    static readonly string[] _expectedV2 = { "v2" };

    sealed record FakeDb(string Value);

    [Test]
    public async Task ObserveIsLoaded_ReplaysCurrentAndTracksChangesUntilDisposed()
    {
        using var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithBytes(Encoding.UTF8.GetBytes("v1"))
            .Build();

        var withReplay = new List<bool>();
        var withoutReplay = new List<bool>();

        using var sub1 = provider.ObserveIsLoaded(replayCurrent: true).Subscribe(v => withReplay.Add(v));
        using var sub2 = provider.ObserveIsLoaded(replayCurrent: false).Subscribe(v => withoutReplay.Add(v));

        await provider.LoadAsync();
        provider.Unload();

        sub1.Dispose();
        await provider.LoadAsync();

        Assert.That(withReplay, Is.EqualTo(_expectedFalseTrueFalse));
        Assert.That(withoutReplay, Is.EqualTo(_expectedTrueFalseTrue));
    }

    [Test]
    public async Task ObserveDatabase_ReplaysLoadedValueAndNotifiesReloads()
    {
        var version = 0;
        using var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithLoader((_, _) => new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"v{++version}")))
            .Build();

        var beforeLoad = new List<string>();
        using var subBefore = provider.ObserveDatabase().Subscribe(db => beforeLoad.Add(db.Value));

        await provider.LoadAsync();

        var afterLoad = new List<string>();
        using var subAfter = provider.ObserveDatabase(replayCurrent: true).Subscribe(db => afterLoad.Add(db.Value));

        var afterLoadNoReplay = new List<string>();
        using var subAfterNoReplay = provider
            .ObserveDatabase(replayCurrent: false)
            .Subscribe(db => afterLoadNoReplay.Add(db.Value));

        await provider.ReloadAsync();

        Assert.That(beforeLoad, Is.EqualTo(_expectedV1V2));
        Assert.That(afterLoad, Is.EqualTo(_expectedV1V2));
        Assert.That(afterLoadNoReplay, Is.EqualTo(_expectedV2));
    }

    [Test]
    public async Task ObserveLoaded_LoadFailed_And_Unloaded_ForwardEvents()
    {
        var shouldFail = false;
        using var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithLoader(
                (_, _) =>
                {
                    if (shouldFail)
                    {
                        throw new InvalidOperationException("failed");
                    }

                    return new ValueTask<byte[]>(Encoding.UTF8.GetBytes("ok"));
                }
            )
            .Build();

        var loadedCount = 0;
        var failedCount = 0;
        var unloadedCount = 0;

        using var d1 = provider.ObserveLoaded().Subscribe(_ => loadedCount++);
        using var d2 = provider.ObserveLoadFailed().Subscribe(_ => failedCount++);
        using var d3 = provider.ObserveUnloaded().Subscribe(_ => unloadedCount++);

        await provider.LoadAsync();
        shouldFail = true;
        Assert.ThrowsAsync<MasterDataLoadException>(async () => await provider.ReloadAsync());
        provider.Unload();

        Assert.That(loadedCount, Is.EqualTo(1));
        Assert.That(failedCount, Is.EqualTo(1));
        Assert.That(unloadedCount, Is.EqualTo(1));
    }

    [Test]
    public void ObserveIsLoaded_ReplayCurrentWithTake1_DetachesSynchronouslyWithoutLeak()
    {
        var tracking = new TrackingProvider { IsLoaded = true };
        var received = new List<bool>();

        using var sub = tracking.ObserveIsLoaded(replayCurrent: true).Take(1).Subscribe(v => received.Add(v));

        Assert.That(received, Is.EqualTo(_expectedTrueOnly));
        Assert.That(tracking.IsLoadedSubscriberCount, Is.EqualTo(0));
    }

    [Test]
    public async Task ObserveDatabase_ReplayCurrentWithTake1_DetachesWhenLoadedAndWaitsWhenUnloaded()
    {
        var tracking = new TrackingProvider();
        var waitingReceived = new List<string>();
        using var waitingSub = tracking
            .ObserveDatabase(replayCurrent: true)
            .Take(1)
            .Subscribe(db => waitingReceived.Add(db.Value));

        Assert.That(waitingReceived, Is.Empty);
        Assert.That(tracking.LoadedSubscriberCount, Is.EqualTo(1));

        tracking.EmitLoaded(new FakeDb("first"));
        Assert.That(waitingReceived, Is.EqualTo(_expectedFirstOnly));
        Assert.That(tracking.LoadedSubscriberCount, Is.EqualTo(0));

        // Now already loaded: replayCurrent + Take(1) should emit synchronously and detach immediately
        var immediateReceived = new List<string>();
        using var immediateSub = tracking
            .ObserveDatabase(replayCurrent: true)
            .Take(1)
            .Subscribe(db => immediateReceived.Add(db.Value));

        Assert.That(immediateReceived, Is.EqualTo(_expectedFirstOnly));
        Assert.That(tracking.LoadedSubscriberCount, Is.EqualTo(0));

        await Task.CompletedTask;
    }

    [Test]
    public async Task SubscriberException_DoesNotBreakOtherSubscribersOrSubsequentEvents()
    {
        var version = 0;
        using var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithLoader((_, _) => new ValueTask<byte[]>(Encoding.UTF8.GetBytes($"v{++version}")))
            .Build();

        var healthyValues = new List<string>();
        using var badSub = provider
            .ObserveDatabase(replayCurrent: false)
            .Subscribe(_ => throw new InvalidOperationException("observer-boom"));
        using var goodSub = provider.ObserveDatabase(replayCurrent: false).Subscribe(db => healthyValues.Add(db.Value));

        await provider.LoadAsync();
        await provider.ReloadAsync();

        Assert.That(healthyValues, Is.EqualTo(_expectedV1V2));
    }

    [Test]
    public async Task Dispose_NotifiesUnloadedAndIsLoadedFalse_AndNullGuardsThrow()
    {
        IMasterDataProvider nullUntyped = null!;
        IMasterDataProvider<FakeDb> nullTyped = null!;
        Assert.Throws<ArgumentNullException>(() => nullUntyped.ObserveIsLoaded());
        Assert.Throws<ArgumentNullException>(() => nullTyped.ObserveDatabase());
        Assert.Throws<ArgumentNullException>(() => nullTyped.ObserveLoaded());
        Assert.Throws<ArgumentNullException>(() => nullUntyped.ObserveLoadFailed());
        Assert.Throws<ArgumentNullException>(() => nullUntyped.ObserveUnloaded());

        var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithBytes(Encoding.UTF8.GetBytes("v1"))
            .Build();

        var isLoadedValues = new List<bool>();
        var unloadedCount = 0;
        using var d1 = provider.ObserveIsLoaded(replayCurrent: false).Subscribe(v => isLoadedValues.Add(v));
        using var d2 = provider.ObserveUnloaded().Subscribe(_ => unloadedCount++);

        await provider.LoadAsync();
        provider.Dispose();

        Assert.That(isLoadedValues, Is.EqualTo(_expectedTrueFalse));
        Assert.That(unloadedCount, Is.EqualTo(1));
    }

    [Test]
    public async Task ConcurrentLoadUnloadAndSubscribeDispose_CompletesWithoutException()
    {
        using var provider = MasterDataProvider
            .Create(b => new FakeDb(Encoding.UTF8.GetString(b)))
            .WithBytes(Encoding.UTF8.GetBytes("concurrent"))
            .Build();

        var tasks = new List<Task>();
        for (var i = 0; i < 4; i++)
        {
            tasks.Add(
                Task.Run(async () =>
                {
                    for (var j = 0; j < 40; j++)
                    {
                        await provider.LoadAsync();
                        provider.Unload();
                    }
                })
            );
            tasks.Add(
                Task.Run(() =>
                {
                    for (var j = 0; j < 40; j++)
                    {
                        using var s1 = provider.ObserveIsLoaded(replayCurrent: true).Subscribe(_ => { });
                        using var s2 = provider.ObserveDatabase(replayCurrent: true).Subscribe(_ => { });
                    }
                })
            );
        }

        await Task.WhenAll(tasks);
    }

    [Test]
    public void R3Assembly_ExposesExactDesignedPublicTypes()
    {
        var expected = new[] { "UnityKits.MasterSerializer.MasterDataR3Extensions" };
        var actual = typeof(MasterDataR3Extensions)
            .Assembly.GetExportedTypes()
            .Where(t => !t.IsNested)
            .Select(t => t.FullName!)
            .OrderBy(n => n)
            .ToArray();

        Assert.That(actual, Is.EqualTo(expected));
    }

    sealed class TrackingProvider : IMasterDataProvider<FakeDb>
    {
        Action<MasterDataLoadedEventArgs<FakeDb>>? _loaded;
        Action<bool>? _isLoadedChanged;
        FakeDb? _current;

        public int LoadedSubscriberCount => _loaded?.GetInvocationList().Length ?? 0;
        public int IsLoadedSubscriberCount => _isLoadedChanged?.GetInvocationList().Length ?? 0;

        public string Key => "Tracking";
        public bool IsLoaded { get; set; }
        public int LastByteCount => 0;
        public int LoadCount => 0;
        public DateTimeOffset? LastLoadedAtUtc => null;
        public Exception? LastError => null;
        public FakeDb Database => _current ?? throw new InvalidOperationException();

        public event Action<MasterDataLoadedEventArgs<FakeDb>>? Loaded
        {
            add => _loaded += value;
            remove => _loaded -= value;
        }

        public event Action<MasterDataLoadFailedEventArgs>? LoadFailed
        {
            add { }
            remove { }
        }

        public event Action? Unloaded
        {
            add { }
            remove { }
        }

        public event Action<bool>? IsLoadedChanged
        {
            add => _isLoadedChanged += value;
            remove => _isLoadedChanged -= value;
        }

        public void EmitLoaded(FakeDb db)
        {
            _current = db;
            IsLoaded = true;
            _loaded?.Invoke(new MasterDataLoadedEventArgs<FakeDb>(db, Key, 1, 1, DateTimeOffset.UtcNow));
        }

        public bool TryGetDatabase(out FakeDb database)
        {
            database = _current!;
            return _current != null;
        }

        public ValueTask<FakeDb> LoadAsync(CancellationToken cancellationToken = default) =>
            new(_current ?? new FakeDb("x"));

        public ValueTask<FakeDb> ReloadAsync(CancellationToken cancellationToken = default) =>
            new(_current ?? new FakeDb("x"));

        public ValueTask ReloadUntypedAsync(CancellationToken cancellationToken = default) => ValueTask.CompletedTask;

        public void Unload() => _current = null;

        public void Dispose() { }
    }
}
