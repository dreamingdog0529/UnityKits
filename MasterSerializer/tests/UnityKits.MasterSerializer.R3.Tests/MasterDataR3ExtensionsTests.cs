using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;

namespace UnityKits.MasterSerializer.R3.Tests;

public sealed class MasterDataR3ExtensionsTests
{
    static readonly bool[] _expectedFalseTrueFalse = { false, true, false };
    static readonly bool[] _expectedTrueFalseTrue = { true, false, true };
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
}
