using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Tests;

public class BagStoreTests
{
    private static readonly string[] _expected = new[] { "a", "b" };

    private static BagStore<string, SampleItem> CreateStore() => new(item => item.ItemId);

    [Test]
    public void Upsert_NewKey_AddsValue()
    {
        var store = CreateStore();

        var result = store.Upsert(new SampleItem("sword", 1));

        Assert.That(result, Is.EqualTo(new SampleItem("sword", 1)));
        Assert.That(store.TryGetValue("sword", out var value), Is.True);
        Assert.That(value, Is.EqualTo(result));
    }

    [Test]
    public void Update_ExistingKey_RunsUpdater()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        var result = store.Update("sword", existing => existing with { Count = existing.Count + 1 });

        Assert.That(result.Count, Is.EqualTo(2));
    }

    [Test]
    public void Update_MissingKey_Throws()
    {
        var store = CreateStore();
        Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => store.Update("missing", e => e));
    }

    [Test]
    public void Set_KeyMismatch_Throws()
    {
        var store = CreateStore();
        Assert.Throws<InvalidOperationException>(() => store.Set("sword", new SampleItem("other", 1)));
    }

    [Test]
    public void GetOrAdd_CreatesOnce()
    {
        var store = CreateStore();
        var first = store.GetOrAdd("potion", id => new SampleItem(id, 1));
        var second = store.GetOrAdd("potion", _ => throw new InvalidOperationException("must not create"));
        Assert.That(first, Is.EqualTo(second));
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void TryGetValue_MissingKey_ReturnsFalse()
    {
        var store = CreateStore();
        Assert.That(store.TryGetValue("missing", out _), Is.False);
    }

    [Test]
    public void Remove_ExistingKey_RemovesAndReturnsTrue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        Assert.That(store.Remove("sword"), Is.True);
        Assert.That(store.TryGetValue("sword", out _), Is.False);
    }

    [Test]
    public void Remove_MissingKey_ReturnsFalse()
    {
        var store = CreateStore();
        Assert.That(store.Remove("missing"), Is.False);
    }

    [Test]
    public void Snapshot_ReflectsCurrentItems()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));
        store.Upsert(new SampleItem("b", 2));

        Assert.That(store.Snapshot.Count, Is.EqualTo(2));
        Assert.That(store.Snapshot.Keys.OrderBy(k => k), Is.EqualTo(_expected));
    }

    [Test]
    public void Enumeration_ViaInterface_YieldsAllValues()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));
        store.Upsert(new SampleItem("b", 2));

        IBag<string, SampleItem> bag = store;
        var enumerated = new List<SampleItem>();
        foreach (var item in bag)
            enumerated.Add(item);

        Assert.That(
            enumerated.OrderBy(item => item.ItemId),
            Is.EqualTo(new[] { new SampleItem("a", 1), new SampleItem("b", 2) })
        );
    }

    [Test]
    public void Enumeration_EmptyBag_YieldsNothing()
    {
        IBag<string, SampleItem> bag = CreateStore();

        Assert.That(bag, Is.Empty);
    }

    [Test]
    public void Enumeration_UsesValuesFromEnumeratorCreation_MutationsDuringEnumerationDoNotThrow()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));
        store.Upsert(new SampleItem("b", 2));

        using var enumerator = store.GetEnumerator();
        store.Upsert(new SampleItem("c", 3));
        store.Remove("a");

        var enumerated = new List<SampleItem>();
        Assert.DoesNotThrow(() =>
        {
            while (enumerator.MoveNext())
                enumerated.Add(enumerator.Current);
        });
        Assert.That(
            enumerated.OrderBy(item => item.ItemId),
            Is.EqualTo(new[] { new SampleItem("a", 1), new SampleItem("b", 2) })
        );
    }

    [Test]
    public void Enumeration_DoesNotRaiseChanged_AndMutationsDuringEnumerationRaiseChangedNormally()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));

        var events = new List<PlayerDataChangeKind>();
        store.Changed += change => events.Add(change.Kind);

        var enumeratedCount = 0;
        foreach (var _ in store)
            enumeratedCount++;

        Assert.That(enumeratedCount, Is.EqualTo(1));
        Assert.That(events, Is.Empty);

        using var enumerator = store.GetEnumerator();
        Assert.That(enumerator.MoveNext(), Is.True);
        store.Upsert(new SampleItem("b", 2));
        store.Remove("a");
        var remaining = 0;
        while (enumerator.MoveNext())
            remaining++;
        Assert.That(remaining, Is.EqualTo(0));

        Assert.That(events, Is.EqualTo(new[] { PlayerDataChangeKind.Upserted, PlayerDataChangeKind.Removed }));
    }

    [Test]
    public async Task Enumeration_DuringConcurrentWrites_DoesNotThrow()
    {
        var store = CreateStore();
        for (var i = 0; i < 50; i++)
            store.Upsert(new SampleItem("seed" + i, i));

        using var cts = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            var i = 0;
            while (!cts.IsCancellationRequested)
            {
                var key = "k" + (i % 500);
                store.Upsert(new SampleItem(key, i));
                i++;
            }
        });

        try
        {
            for (var round = 0; round < 200; round++)
            {
                foreach (var item in store)
                    Assert.That(item, Is.Not.Null);
            }
        }
        finally
        {
            cts.Cancel();
            await writer;
        }
    }

    [Test]
    public void Clear_EmptiesBag()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));
        store.Clear();
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void Upsert_ConcurrentDistinctKeys_NoLostUpdates()
    {
        var store = CreateStore();
        const int keyCount = 200;

        Parallel.For(0, keyCount, i =>
        {
            var key = "k" + i;
            store.Upsert(new SampleItem(key, i));
        });

        Assert.That(store.Snapshot.Count, Is.EqualTo(keyCount));
    }

    [Test]
    public void Changed_FiresUpsertedAndRemoved()
    {
        var store = CreateStore();
        var events = new System.Collections.Generic.List<PlayerDataChangeKind>();
        store.Changed += change => events.Add(change.Kind);

        store.Upsert(new SampleItem("sword", 1));
        store.Remove("sword");

        Assert.That(events, Is.EqualTo(new[] { PlayerDataChangeKind.Upserted, PlayerDataChangeKind.Removed }));
    }

    [Test]
    public void TryUpdate_WithState_AppliesUpdaterAndThreadsState()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        var found = store.TryUpdate(
            "sword",
            3,
            static (amount, existing) => existing with { Count = existing.Count + amount },
            out var updated
        );

        Assert.That(found, Is.True);
        Assert.That(updated.Count, Is.EqualTo(4));
    }

    [Test]
    public void TryUpdate_WithState_MissingKey_ReturnsFalse()
    {
        var store = CreateStore();
        var found = store.TryUpdate(
            "missing",
            3,
            static (amount, existing) => existing with { Count = existing.Count + amount },
            out _
        );
        Assert.That(found, Is.False);
    }

    [Test]
    public void Update_WithState_ExistingKey_RunsUpdater()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        var result = store.Update("sword", 3, static (amount, existing) =>
            existing with
            {
                Count = existing.Count + amount,
            }
        );

        Assert.That(result.Count, Is.EqualTo(4));
    }

    [Test]
    public void Update_WithState_MissingKey_Throws()
    {
        var store = CreateStore();
        Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() =>
            store.Update("missing", 3, static (amount, existing) => existing with { Count = existing.Count + amount })
        );
    }

    [Test]
    public void GetOrAdd_WithState_CreatesOnceUsingState()
    {
        var store = CreateStore();
        var first = store.GetOrAdd("potion", 5, static (id, count) => new SampleItem(id, count));
        var second = store.GetOrAdd("potion", 999, static (id, count) => new SampleItem(id, count));

        Assert.That(first, Is.EqualTo(new SampleItem("potion", 5)));
        Assert.That(second, Is.EqualTo(first));
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void Upsert_NewKey_ChangedEventReportsNullPrevious()
    {
        var store = CreateStore();
        BagChange<string, SampleItem>? captured = null;
        store.Changed += change => captured = change;

        store.Upsert(new SampleItem("sword", 1));

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Value.Previous, Is.Null);
        Assert.That(captured.Value.Value, Is.EqualTo(new SampleItem("sword", 1)));
    }

    [Test]
    public void Upsert_ExistingKey_ChangedEventReportsActualPreviousValue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        BagChange<string, SampleItem>? captured = null;
        store.Changed += change => captured = change;
        store.Upsert(new SampleItem("sword", 2));

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Value.Previous, Is.EqualTo(new SampleItem("sword", 1)));
        Assert.That(captured.Value.Value, Is.EqualTo(new SampleItem("sword", 2)));
    }

    [Test]
    public void TryUpdate_ExistingKey_ChangedEventReportsActualPreviousValue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        BagChange<string, SampleItem>? captured = null;
        store.Changed += change => captured = change;
        var updated = store.Update("sword", existing => existing with { Count = existing.Count + 1 });

        Assert.That(updated.Count, Is.EqualTo(2));
        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Value.Previous, Is.EqualTo(new SampleItem("sword", 1)));
        Assert.That(captured.Value.Value, Is.EqualTo(new SampleItem("sword", 2)));
    }

    [Test]
    public void TryUpdate_ConcurrentSameKey_ChangedPreviousIsImmediatelyPrecedingValue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 0));

        const int threads = 8;
        const int perThread = 5000;
        var violations = new System.Collections.Concurrent.ConcurrentBag<(int Previous, int Value)>();
        var eventCount = 0;
        store.Changed += change =>
        {
            if (change.Kind != PlayerDataChangeKind.Upserted)
                return;
            Interlocked.Increment(ref eventCount);
            if (change.Previous is null || change.Value is null || change.Value.Count != change.Previous.Count + 1)
                violations.Add((change.Previous?.Count ?? -1, change.Value?.Count ?? -1));
        };

        Parallel.For(0, threads, threadIndex =>
        {
            for (var i = 0; i < perThread; i++)
                store.TryUpdate(
                    "sword",
                    1,
                    static (amount, existing) => existing with { Count = existing.Count + amount },
                    out _
                );
        });

        Assert.That(eventCount, Is.EqualTo(threads * perThread));
        Assert.That(violations, Is.Empty, "every Changed event's Previous must be the value its own write replaced");
        Assert.That(store["sword"].Count, Is.EqualTo(threads * perThread));
    }

    [Test]
    public void Upsert_ConcurrentSameKey_PreviousNeverCrossesThreads()
    {
        var store = CreateStore();
        const int seedValue = -1;
        store.Upsert(new SampleItem("sword", seedValue));

        const int threads = 8;
        const int perThread = 2000;
        var seenPrevious = new System.Collections.Concurrent.ConcurrentBag<int>();
        store.Changed += change =>
        {
            if (change.Kind == PlayerDataChangeKind.Upserted)
                seenPrevious.Add(change.Previous?.Count ?? seedValue);
        };

        Parallel.For(0, threads, threadIndex =>
        {
            for (var i = 0; i < perThread; i++)
            {
                var value = threadIndex * perThread + i;
                store.Upsert(new SampleItem("sword", value));
            }
        });

        var writtenValues = new System.Collections.Generic.HashSet<int> { seedValue };
        for (var t = 0; t < threads; t++)
        for (var i = 0; i < perThread; i++)
            writtenValues.Add(t * perThread + i);

        Assert.That(seenPrevious, Has.Count.EqualTo(threads * perThread));
        foreach (var previous in seenPrevious)
            Assert.That(writtenValues, Does.Contain(previous));
    }

    [Test]
    public void TryUpdate_ConcurrentSameKey_RecordType_NoLostUpdates()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 0));

        const int threads = 8;
        const int perThread = 5000;

        Parallel.For(0, threads, threadIndex =>
        {
            for (var i = 0; i < perThread; i++)
            {
                store.TryUpdate(
                    "sword",
                    1,
                    static (amount, existing) => existing with { Count = existing.Count + amount },
                    out _
                );
            }
        });

        Assert.That(store["sword"].Count, Is.EqualTo(threads * perThread));
    }

    [Test]
    public void Constructor_NullKeySelector_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new BagStore<string, SampleItem>(null!));
    }

    [Test]
    public void Indexer_ExistingKey_ReturnsValue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 3));
        Assert.That(store["sword"], Is.EqualTo(new SampleItem("sword", 3)));
    }

    [Test]
    public void Indexer_MissingKey_Throws()
    {
        var store = CreateStore();
        Assert.Throws<KeyNotFoundException>(() => _ = store["missing"]);
    }

    [Test]
    public void ContainsKey_ReflectsPresence()
    {
        var store = CreateStore();
        Assert.That(store.ContainsKey("sword"), Is.False);
        store.Upsert(new SampleItem("sword", 1));
        Assert.That(store.ContainsKey("sword"), Is.True);
    }

    [Test]
    public void Set_MatchingKey_Upserts()
    {
        var store = CreateStore();
        store.Set("sword", new SampleItem("sword", 1));
        store.Set("sword", new SampleItem("sword", 5));
        Assert.That(store["sword"].Count, Is.EqualTo(5));
    }

    [Test]
    public void Upsert_NullEntity_Throws()
    {
        var store = CreateStore();
        Assert.Throws<ArgumentNullException>(() => store.Upsert(null!));
    }

    [Test]
    public void Set_NullEntity_Throws()
    {
        var store = CreateStore();
        Assert.Throws<ArgumentNullException>(() => store.Set("sword", null!));
    }

    [Test]
    public void TryUpdate_NullUpdater_Throws()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));
        Assert.Throws<ArgumentNullException>(() => store.TryUpdate("sword", null!, out _));
    }

    [Test]
    public void GetOrAdd_NullFactory_Throws()
    {
        var store = CreateStore();
        Assert.Throws<ArgumentNullException>(() => store.GetOrAdd("x", (Func<string, SampleItem>)null!));
    }

    [Test]
    public void GetOrAdd_FactoryReturningNull_Throws()
    {
        var store = CreateStore();
        Assert.Throws<InvalidOperationException>(() => store.GetOrAdd("x", _ => null!));
    }

    [Test]
    public void GetOrAdd_KeyMismatch_Throws()
    {
        var store = CreateStore();
        Assert.Throws<InvalidOperationException>(() => store.GetOrAdd("sword", _ => new SampleItem("other", 1)));
    }

    [Test]
    public void Clear_RaisesClearedEvent()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("a", 1));
        BagChange<string, SampleItem>? captured = null;
        store.Changed += change => captured = change;

        store.Clear();

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Value.Kind, Is.EqualTo(PlayerDataChangeKind.Cleared));
        Assert.That(store.Count, Is.EqualTo(0));
    }

    [Test]
    public void Clear_AlreadyEmpty_IsNoOpAndDoesNotRaise()
    {
        var store = CreateStore();
        var raised = 0;
        store.Changed += _ => raised++;

        store.Clear();

        Assert.That(raised, Is.EqualTo(0));
    }

    [Test]
    public void TryUpdate_ExistingKey_ReturnsTrue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));

        var found = store.TryUpdate("sword", existing => existing with { Count = 10 }, out var updated);

        Assert.That(found, Is.True);
        Assert.That(updated.Count, Is.EqualTo(10));
    }

    [Test]
    public void TryUpdate_MissingKey_ReturnsFalse()
    {
        var store = CreateStore();
        var found = store.TryUpdate("missing", existing => existing, out var updated);
        Assert.That(found, Is.False);
        Assert.That(updated, Is.Null);
    }

    [Test]
    public void GetOrAdd_ConcurrentSameKey_CreatesOnce()
    {
        var store = CreateStore();
        const int threads = 16;
        var created = 0;

        Parallel.For(0, threads, _ =>
        {
            store.GetOrAdd("potion", id =>
            {
                Interlocked.Increment(ref created);
                return new SampleItem(id, 1);
            });
        });

        Assert.That(store.Count, Is.EqualTo(1));
        Assert.That(store["potion"].Count, Is.EqualTo(1));
        Assert.That(store.ContainsKey("potion"), Is.True);
    }

    [Test]
    public async Task MutatingRetrievedElementInPlace_DoesNotMarkDirty()
    {
        var directory = Path.Combine(Path.GetTempPath(), "UnityKits.SaveData.Tests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new TestSaveSession(
                new DirectorySaveBackend(directory, NullLogger<DirectorySaveBackend>.Instance)
            );
            var bag = session.AddCollection<string, MutableItem>("items", item => item.ItemId);
            bag.Upsert(new MutableItem { ItemId = "sword", Count = 1 });
            await session.CommitAsync();
            Assert.That(session.IsDirty, Is.False);

            var changes = 0;
            bag.Changed += _ => changes++;
            Assert.That(bag.TryGetValue("sword", out var retrieved), Is.True);
            retrieved.Count = 99;

            Assert.That(bag["sword"].Count, Is.EqualTo(99), "the in-place mutation itself is visible through the bag");
            Assert.That(changes, Is.EqualTo(0), "in-place mutation is not tracked as a change");
            Assert.That(session.IsDirty, Is.False, "in-place mutation must not dirty the session");
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task EnumeratingSnapshot_DuringConcurrentWrites_DoesNotThrow()
    {
        var store = CreateStore();
        for (var i = 0; i < 50; i++)
            store.Upsert(new SampleItem("seed" + i, i));

        using var cts = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            var i = 0;
            while (!cts.IsCancellationRequested)
            {
                var key = "k" + (i % 500);
                store.Upsert(new SampleItem(key, i));
                i++;
            }
        });

        try
        {
            for (var round = 0; round < 200; round++)
            {
                foreach (var pair in store.Snapshot)
                {
                    Assert.That(pair.Value, Is.Not.Null);
                    Assert.That(
                        pair.Value.ItemId,
                        Is.EqualTo(pair.Key),
                        "each key's value must be readable atomically while other threads write"
                    );
                }
            }
        }
        finally
        {
            cts.Cancel();
            await writer;
        }
    }

    [Test]
    public void Upsert_WithState_UpdaterMayRunMultipleTimesUnderContention()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 0));

        const int threads = 8;
        const int perThread = 2000;
        var updaterCalls = 0;
        using var start = new ManualResetEventSlim(false);
        var tasks = new Task[threads];
        for (var t = 0; t < threads; t++)
        {
            tasks[t] = Task.Run(() =>
            {
                start.Wait();
                for (var i = 0; i < perThread; i++)
                {
                    store.TryUpdate(
                        "sword",
                        1,
                        (amount, existing) =>
                        {
                            Interlocked.Increment(ref updaterCalls);
                            return existing with { Count = existing.Count + amount };
                        },
                        out _
                    );
                }
            });
        }

        start.Set();
        Task.WaitAll(tasks);

        Assert.That(
            store["sword"].Count,
            Is.EqualTo(threads * perThread),
            "no update may be lost even when updaters re-run"
        );
        Assert.That(
            updaterCalls,
            Is.GreaterThan(threads * perThread),
            "CAS contention must re-run the state-carrying updater at least once"
        );

        var factoryStore = CreateStore();
        const int factoryThreads = 16;
        var factoryCalls = 0;
        var returned = new SampleItem[factoryThreads];
        using var factoryStart = new ManualResetEventSlim(false);
        var factoryTasks = new Task[factoryThreads];
        for (var t = 0; t < factoryThreads; t++)
        {
            var index = t;
            factoryTasks[t] = Task.Run(() =>
            {
                factoryStart.Wait();
                returned[index] = factoryStore.GetOrAdd("potion", 7, (id, count) =>
                {
                    Interlocked.Increment(ref factoryCalls);
                    Thread.Sleep(20);
                    return new SampleItem(id, count);
                });
            });
        }

        factoryStart.Set();
        Task.WaitAll(factoryTasks);

        Assert.That(
            factoryCalls,
            Is.GreaterThan(1),
            "competing threads may each run the state-carrying factory before one value wins"
        );
        Assert.That(factoryStore.Count, Is.EqualTo(1));
        var stored = factoryStore["potion"];
        Assert.That(stored, Is.EqualTo(new SampleItem("potion", 7)));
        foreach (var value in returned)
            Assert.That(value, Is.SameAs(stored), "GetOrAdd must only ever return the value that was actually stored");
    }

    [Test]
    public void Upsert_ConcurrentSameKey_StoreStateStaysExact()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", -1));

        const int threads = 8;
        const int perThread = 2000;
        Parallel.For(0, threads, threadIndex =>
        {
            for (var i = 0; i < perThread; i++)
                store.Upsert(new SampleItem("sword", threadIndex * perThread + i));
        });

        var writtenValues = new HashSet<int>();
        for (var t = 0; t < threads; t++)
        for (var i = 0; i < perThread; i++)
            writtenValues.Add(t * perThread + i);

        Assert.That(store.Count, Is.EqualTo(1));
        Assert.That(store.Snapshot.Count, Is.EqualTo(1));
        var final = store["sword"];
        Assert.That(
            writtenValues,
            Does.Contain(final.Count),
            "the stored value must be exactly one of the written values, never a mix"
        );

        store.Upsert(new SampleItem("sword", -777));
        Assert.That(store["sword"], Is.EqualTo(new SampleItem("sword", -777)));
        Assert.That(store.Count, Is.EqualTo(1));
    }

    [Test]
    public void Remove_RaisesChangedWithPreviousValue()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 4));
        BagChange<string, SampleItem>? captured = null;
        store.Changed += change => captured = change;

        store.Remove("sword");

        Assert.That(captured, Is.Not.Null);
        Assert.That(captured!.Value.Kind, Is.EqualTo(PlayerDataChangeKind.Removed));
        Assert.That(captured.Value.Previous, Is.EqualTo(new SampleItem("sword", 4)));
        Assert.That(captured.Value.Value, Is.Null);
    }

    [Test]
    public void TryUpdate_ReentrantUpdateInUpdater_DoesNotCorruptPreviousNotification()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));
        store.Upsert(new SampleItem("shield", 10));

        var changes = new List<BagChange<string, SampleItem>>();
        store.Changed += changes.Add;

        var interfered = false;
        var updated = store.TryUpdate(
            "sword",
            existing =>
            {
                if (!interfered)
                {
                    interfered = true;
                    store.TryUpdate("shield", s => s with { Count = s.Count + 5 }, out _);
                    store.Upsert(new SampleItem("sword", 50));
                }
                return existing with { Count = existing.Count + 1 };
            },
            out var result
        );

        Assert.That(updated, Is.True);
        Assert.That(result, Is.EqualTo(new SampleItem("sword", 51)));
        Assert.That(changes, Has.Count.EqualTo(3));

        Assert.That(changes[0].Key, Is.EqualTo("shield"));
        Assert.That(changes[0].Previous, Is.EqualTo(new SampleItem("shield", 10)));
        Assert.That(changes[0].Value, Is.EqualTo(new SampleItem("shield", 15)));

        Assert.That(changes[1].Key, Is.EqualTo("sword"));
        Assert.That(changes[1].Previous, Is.EqualTo(new SampleItem("sword", 1)));
        Assert.That(changes[1].Value, Is.EqualTo(new SampleItem("sword", 50)));

        Assert.That(changes[2].Key, Is.EqualTo("sword"));
        Assert.That(changes[2].Previous, Is.EqualTo(new SampleItem("sword", 50)));
        Assert.That(changes[2].Value, Is.EqualTo(new SampleItem("sword", 51)));
    }

    [Test]
    public void CaptureForEdit_AndTryReplaceForEdit_AppliesDiffOnMatchingVersionAndDefersNotification()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));
        store.Upsert(new SampleItem("shield", 2));

        var changes = new List<BagChange<string, SampleItem>>();
        store.Changed += changes.Add;

        var snapshot = store.CaptureForEdit();
        var next = new Dictionary<string, SampleItem>
        {
            ["sword"] = new SampleItem("sword", 5),
            ["potion"] = new SampleItem("potion", 3),
        };

        var applied = store.TryReplaceForEdit(snapshot.Version, next, out var notify);
        Assert.That(applied, Is.True);
        Assert.That(store.Count, Is.EqualTo(2));
        Assert.That(store["sword"].Count, Is.EqualTo(5));
        Assert.That(store["potion"].Count, Is.EqualTo(3));
        Assert.That(store.ContainsKey("shield"), Is.False);
        Assert.That(changes, Is.Empty, "notification must be returned to execute outside the mutation lock");
        Assert.That((object?)notify, Is.Not.Null);

        notify!();
        Assert.That(changes.Any(c => c.Kind == PlayerDataChangeKind.Removed && c.Key == "shield"), Is.True);
        Assert.That(
            changes.Any(c => c.Kind == PlayerDataChangeKind.Upserted && c.Key == "sword" && c.Value!.Count == 5),
            Is.True
        );
        Assert.That(
            changes.Any(c => c.Kind == PlayerDataChangeKind.Upserted && c.Key == "potion" && c.Value!.Count == 3),
            Is.True
        );
    }

    [Test]
    public void TryReplaceForEdit_StaleVersion_ReturnsFalseWithoutMutating()
    {
        var store = CreateStore();
        store.Upsert(new SampleItem("sword", 1));
        var snapshot = store.CaptureForEdit();
        store.Upsert(new SampleItem("sword", 2));

        var next = new Dictionary<string, SampleItem> { ["sword"] = new SampleItem("sword", 99) };
        var applied = store.TryReplaceForEdit(snapshot.Version, next, out var notify);
        Assert.That(applied, Is.False);
        Assert.That((object?)notify, Is.Null);
        Assert.That(store["sword"].Count, Is.EqualTo(2));
    }
}

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class MutableItem
{
    [MemoryPackOrder(0)]
    public string ItemId { get; set; } = string.Empty;

    [MemoryPackOrder(1)]
    public int Count { get; set; }
}
