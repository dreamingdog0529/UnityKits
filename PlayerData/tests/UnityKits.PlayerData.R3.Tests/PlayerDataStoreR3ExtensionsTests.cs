using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityKits.PlayerData.Documents;
using UnityKits.PlayerData.Persistence;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.R3.Tests;

public class PlayerDataStoreR3ExtensionsTests
{
    private static readonly int[] _expected = new[] { 1, 2 };
    private static readonly bool[] _expectedDirtyCycle = new[] { true, false };

    [Test]
    public void AsObservable_DefaultReplay_EmitsCurrentThenUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<SampleData>();
        using var subscription = store.AsObservable().Subscribe(value => received.Add(value));

        store.Update(_ => new SampleData("x", 42));

        Assert.That(received, Is.EqualTo(new[] { new SampleData("x", 0), new SampleData("x", 42) }));
    }

    [Test]
    public void AsObservable_ReplayFalse_EmitsOnlyUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        SampleData? received = null;
        using var subscription = store.AsObservable(replayCurrent: false).Subscribe(value => received = value);

        store.Update(_ => new SampleData("x", 42));

        Assert.That(received, Is.EqualTo(new SampleData("x", 42)));
    }

    [Test]
    public void AsChangeObservable_DefaultNoReplay_EmitsOnlyChangesAndDetachesOnDispose()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<DocChange<SampleData>>();
        var subscription = store.AsChangeObservable().Subscribe(received.Add);

        Assert.That(received, Is.Empty);

        store.Update(_ => new SampleData("x", 1));
        subscription.Dispose();
        subscription.Dispose();
        store.Update(_ => new SampleData("x", 2));

        Assert.That(received, Has.Count.EqualTo(1));
        Assert.That(received[0].Previous, Is.EqualTo(new SampleData("x", 0)));
        Assert.That(received[0].Current, Is.EqualTo(new SampleData("x", 1)));
    }

    [Test]
    public void AsChangeObservable_ReplayTrue_EmitsCurrentThenChanges()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<DocChange<SampleData>>();
        using var subscription = store.AsChangeObservable(replayCurrent: true).Subscribe(received.Add);

        store.Update(_ => new SampleData("x", 5));

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(received[0].Previous, Is.Null);
        Assert.That(received[0].Current, Is.EqualTo(new SampleData("x", 0)));
        Assert.That(received[1].Previous, Is.EqualTo(new SampleData("x", 0)));
        Assert.That(received[1].Current, Is.EqualTo(new SampleData("x", 5)));
    }

    [Test]
    public void AsObservable_Collection_UpsertAndRemove_EmitsChanges()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var received = new List<BagChange<string, SampleData>>();
        using var subscription = collection.AsObservable().Subscribe(change => received.Add(change));

        collection.Upsert(new SampleData("a", 1));
        collection.Remove("a");

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(received[0].Kind, Is.EqualTo(PlayerDataChangeKind.Upserted));
        Assert.That(received[1].Kind, Is.EqualTo(PlayerDataChangeKind.Removed));
    }

    [Test]
    public void AsObservable_SubscriptionDisposed_StopsReceivingAndDetachesFromChanged()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var observable = store.AsObservable(replayCurrent: false);

        var firstReceivedCount = 0;
        var subscription = observable.Subscribe(_ => firstReceivedCount++);
        store.Update(_ => new SampleData("x", 1));
        subscription.Dispose();
        subscription.Dispose();
        store.Update(_ => new SampleData("x", 2));

        Assert.That(firstReceivedCount, Is.EqualTo(1));

        SampleData? secondReceived = null;
        using var secondSubscription = observable.Subscribe(value => secondReceived = value);
        store.Update(_ => new SampleData("x", 3));

        Assert.That(secondReceived, Is.EqualTo(new SampleData("x", 3)));
    }

    [Test]
    public void AsObservable_Collection_Clear_EmitsCleared()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        collection.Upsert(new SampleData("a", 1));

        var received = new List<PlayerDataChangeKind>();
        using var subscription = collection.AsObservable().Subscribe(change => received.Add(change.Kind));

        collection.Clear();

        Assert.That(received, Is.EqualTo(new[] { PlayerDataChangeKind.Cleared }));
    }

    [Test]
    public void AsObservable_Collection_SubscriptionDisposed_StopsReceiving()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var receivedCount = 0;
        var subscription = collection.AsObservable().Subscribe(_ => receivedCount++);

        collection.Upsert(new SampleData("a", 1));
        subscription.Dispose();
        subscription.Dispose();
        collection.Upsert(new SampleData("b", 2));

        Assert.That(receivedCount, Is.EqualTo(1));
    }

    [Test]
    public void AsObservable_MultipleSubscribers_AllReceiveUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var a = new List<int>();
        var b = new List<int>();

        using var subA = store.AsObservable(replayCurrent: false).Subscribe(v => a.Add(v.Value));
        using var subB = store.AsObservable(replayCurrent: false).Subscribe(v => b.Add(v.Value));

        store.Update(_ => new SampleData("x", 1));
        store.Update(_ => new SampleData("x", 2));

        Assert.That(a, Is.EqualTo(_expected));
        Assert.That(b, Is.EqualTo(_expected));
    }

    [Test]
    public async Task SessionObservables_NoReplay_EmitOnEventsAndDetachOnDispose()
    {
        var session = new InMemorySession();
        var loadedCount = 0;
        var committedCount = 0;
        var dirtyFlags = new List<bool>();

        var loadedSub = session.LoadedAsObservable().Subscribe(_ => loadedCount++);
        var committedSub = session.CommittedAsObservable().Subscribe(_ => committedCount++);
        var dirtySub = session.DirtyChangedAsObservable().Subscribe(dirtyFlags.Add);

        Assert.That(loadedCount, Is.EqualTo(0));
        Assert.That(committedCount, Is.EqualTo(0));
        Assert.That(dirtyFlags, Is.Empty);

        await session.LoadAsync();
        Assert.That(loadedCount, Is.EqualTo(1));
        dirtyFlags.Clear();

        session.Data.Update(_ => new SampleData("x", 1));
        await session.CommitAsync();

        Assert.That(committedCount, Is.EqualTo(1));
        Assert.That(dirtyFlags, Is.EqualTo(_expectedDirtyCycle));

        loadedSub.Dispose();
        loadedSub.Dispose();
        committedSub.Dispose();
        committedSub.Dispose();
        dirtySub.Dispose();
        dirtySub.Dispose();

        await session.LoadAsync();
        session.Data.Update(_ => new SampleData("x", 2));
        await session.CommitAsync();

        Assert.That(loadedCount, Is.EqualTo(1));
        Assert.That(committedCount, Is.EqualTo(1));
        Assert.That(dirtyFlags, Is.EqualTo(_expectedDirtyCycle));
    }

    [Test]
    public void NullArguments_ThrowArgumentNullException()
    {
        IDoc<SampleData> nullDoc = null!;
        IBag<string, SampleData> nullBag = null!;
        ISaveSession nullSession = null!;

        Assert.Throws<ArgumentNullException>(() => nullDoc.AsObservable());
        Assert.Throws<ArgumentNullException>(() => nullDoc.AsChangeObservable());
        Assert.Throws<ArgumentNullException>(() => nullBag.AsObservable());
        Assert.Throws<ArgumentNullException>(() => nullSession.DirtyChangedAsObservable());
        Assert.Throws<ArgumentNullException>(() => nullSession.LoadedAsObservable());
        Assert.Throws<ArgumentNullException>(() => nullSession.CommittedAsObservable());
    }

    private sealed class InMemorySession : SaveSession
    {
        public InMemorySession()
            : base(new MemorySaveBackend())
        {
            Data = AddDocument("data", () => new SampleData("x", 0));
        }

        public IDoc<SampleData> Data { get; }
    }

    private sealed class MemorySaveBackend : ISaveBackend
    {
        private SaveBundle? _bundle;

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) => new(_bundle);

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            _bundle = bundle;
            return default;
        }
    }
}
