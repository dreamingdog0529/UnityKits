using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.R3.Tests;

public class PlayerDataStoreR3ExtensionsTests
{
    private static readonly int[] _expected = new[] { 1, 2 };
    private static readonly bool[] _expectedDirtyCycle = new[] { true, false };
    private static readonly bool[] _expectedDirtyWithReplay = new[] { false, true, false };
    private static readonly int[] _expectedCounts = new[] { 0, 1, 2, 1, 0 };
    private static readonly int[] _expectedOverwriteCounts = new[] { 0, 1, 2 };
    private static readonly int[] _expectedSingleCount = new[] { 1 };

    [Test]
    public void ObserveValue_DefaultReplay_EmitsCurrentThenUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<SampleData>();
        using var subscription = store.ObserveValue().Subscribe(value => received.Add(value));

        store.Update(_ => new SampleData("x", 42));

        Assert.That(received, Is.EqualTo(new[] { new SampleData("x", 0), new SampleData("x", 42) }));
    }

    [Test]
    public void ObserveValue_ReplayFalse_EmitsOnlyUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        SampleData? received = null;
        using var subscription = store.ObserveValue(replayCurrent: false).Subscribe(value => received = value);

        store.Update(_ => new SampleData("x", 42));

        Assert.That(received, Is.EqualTo(new SampleData("x", 42)));
    }

    [Test]
    public void ObserveChanged_DefaultNoReplay_EmitsOnlyChangesAndDetachesOnDispose()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<DocChange<SampleData>>();
        var subscription = store.ObserveChanged().Subscribe(received.Add);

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
    public void ObserveChanged_ReplayTrue_EmitsCurrentThenChanges()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var received = new List<DocChange<SampleData>>();
        using var subscription = store.ObserveChanged(replayCurrent: true).Subscribe(received.Add);

        store.Update(_ => new SampleData("x", 5));

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(received[0].Previous, Is.Null);
        Assert.That(received[0].Current, Is.EqualTo(new SampleData("x", 0)));
        Assert.That(received[1].Previous, Is.EqualTo(new SampleData("x", 0)));
        Assert.That(received[1].Current, Is.EqualTo(new SampleData("x", 5)));
    }

    [Test]
    public void ObserveChanged_Bag_UpsertAndRemove_EmitsChanges()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var received = new List<BagChange<string, SampleData>>();
        using var subscription = collection.ObserveChanged().Subscribe(change => received.Add(change));

        collection.Upsert(new SampleData("a", 1));
        collection.Remove("a");

        Assert.That(received, Has.Count.EqualTo(2));
        Assert.That(received[0].Kind, Is.EqualTo(PlayerDataChangeKind.Upserted));
        Assert.That(received[1].Kind, Is.EqualTo(PlayerDataChangeKind.Removed));
    }

    [Test]
    public void ObserveCount_Bag_TracksCountWithReplay()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var counts = new List<int>();
        using var subscription = collection.ObserveCount().Subscribe(counts.Add);

        collection.Upsert(new SampleData("a", 1));
        collection.Upsert(new SampleData("b", 2));
        collection.Remove("a");
        collection.Clear();

        Assert.That(counts, Is.EqualTo(_expectedCounts));
    }

    [Test]
    public void ObserveCount_Bag_ExistingKeyOverwrite_DoesNotEmit()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var counts = new List<int>();
        using var subscription = collection.ObserveCount().Subscribe(counts.Add);

        collection.Upsert(new SampleData("a", 1));
        collection.Upsert(new SampleData("a", 2));
        collection.Upsert(new SampleData("b", 3));

        Assert.That(counts, Is.EqualTo(_expectedOverwriteCounts));
    }

    [Test]
    public void ObserveCount_Bag_ReplayFalse_AndDispose_StopsReceiving()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var counts = new List<int>();
        var subscription = collection.ObserveCount(replayCurrent: false).Subscribe(counts.Add);

        Assert.That(counts, Is.Empty);

        collection.Upsert(new SampleData("a", 1));
        Assert.That(counts, Is.EqualTo(_expectedSingleCount));

        subscription.Dispose();
        subscription.Dispose();
        collection.Upsert(new SampleData("b", 2));
        collection.Remove("a");

        Assert.That(counts, Is.EqualTo(_expectedSingleCount));
    }

    [Test]
    public void ObserveValue_SubscriptionDisposed_StopsReceivingAndDetachesFromChanged()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var observable = store.ObserveValue(replayCurrent: false);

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
    public void ObserveChanged_Bag_Clear_EmitsCleared()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        collection.Upsert(new SampleData("a", 1));

        var received = new List<PlayerDataChangeKind>();
        using var subscription = collection.ObserveChanged().Subscribe(change => received.Add(change.Kind));

        collection.Clear();

        Assert.That(received, Is.EqualTo(new[] { PlayerDataChangeKind.Cleared }));
    }

    [Test]
    public void ObserveChanged_Bag_SubscriptionDisposed_StopsReceiving()
    {
        var collection = new BagStore<string, SampleData>(d => d.Id);
        var receivedCount = 0;
        var subscription = collection.ObserveChanged().Subscribe(_ => receivedCount++);

        collection.Upsert(new SampleData("a", 1));
        subscription.Dispose();
        subscription.Dispose();
        collection.Upsert(new SampleData("b", 2));

        Assert.That(receivedCount, Is.EqualTo(1));
    }

    [Test]
    public void ObserveValue_MultipleSubscribers_AllReceiveUpdates()
    {
        var store = new DocStore<SampleData>(() => new SampleData("x", 0));
        var a = new List<int>();
        var b = new List<int>();

        using var subA = store.ObserveValue(replayCurrent: false).Subscribe(v => a.Add(v.Value));
        using var subB = store.ObserveValue(replayCurrent: false).Subscribe(v => b.Add(v.Value));

        store.Update(_ => new SampleData("x", 1));
        store.Update(_ => new SampleData("x", 2));

        Assert.That(a, Is.EqualTo(_expected));
        Assert.That(b, Is.EqualTo(_expected));
    }

    [Test]
    public async Task SessionObservables_EmitOnEventsAndDetachOnDispose()
    {
        var session = new InMemorySession();
        var loadedCount = 0;
        var committedCount = 0;
        var dirtyFlagsNoReplay = new List<bool>();
        var dirtyFlagsWithReplay = new List<bool>();

        var loadedSub = session.ObserveLoaded().Subscribe(_ => loadedCount++);
        var committedSub = session.ObserveCommitted().Subscribe(_ => committedCount++);
        var dirtySub = session.ObserveIsDirty(replayCurrent: false).Subscribe(dirtyFlagsNoReplay.Add);

        Assert.That(loadedCount, Is.EqualTo(0));
        Assert.That(committedCount, Is.EqualTo(0));
        Assert.That(dirtyFlagsNoReplay, Is.Empty);

        await session.LoadAsync();
        Assert.That(loadedCount, Is.EqualTo(1));
        dirtyFlagsNoReplay.Clear();

        using (session.ObserveIsDirty(replayCurrent: true).Subscribe(dirtyFlagsWithReplay.Add))
        {
            session.Data.Update(_ => new SampleData("x", 1));
            await session.CommitAsync();
        }

        Assert.That(committedCount, Is.EqualTo(1));
        Assert.That(dirtyFlagsNoReplay, Is.EqualTo(_expectedDirtyCycle));
        Assert.That(dirtyFlagsWithReplay, Is.EqualTo(_expectedDirtyWithReplay));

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
        Assert.That(dirtyFlagsNoReplay, Is.EqualTo(_expectedDirtyCycle));
    }

    [Test]
    public void NullArguments_ThrowArgumentNullException()
    {
        IDoc<SampleData> nullDoc = null!;
        IBag<string, SampleData> nullBag = null!;
        ISaveSession nullSession = null!;

        Assert.Throws<ArgumentNullException>(() => nullDoc.ObserveValue());
        Assert.Throws<ArgumentNullException>(() => nullDoc.ObserveChanged());
        Assert.Throws<ArgumentNullException>(() => nullBag.ObserveChanged());
        Assert.Throws<ArgumentNullException>(() => nullBag.ObserveCount());
        Assert.Throws<ArgumentNullException>(() => nullSession.ObserveIsDirty());
        Assert.Throws<ArgumentNullException>(() => nullSession.ObserveLoaded());
        Assert.Throws<ArgumentNullException>(() => nullSession.ObserveCommitted());
    }

    private sealed class InMemorySession : SaveSession
    {
        public InMemorySession()
            : base(SaveBackend.InMemory())
        {
            Data = AddDocument("data", () => new SampleData("x", 0));
        }

        public IDoc<SampleData> Data { get; }
    }
}
