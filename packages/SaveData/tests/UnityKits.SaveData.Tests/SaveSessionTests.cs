using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Tests;

public class SaveSessionTests
{
    private static readonly bool[] _expected2 = new[] { true, false };
    private static readonly bool[] _expected = new[] { true };
    private static readonly bool[] _expectedFalse = new[] { false };
    private static readonly int[] _deliveredFirst = new[] { 1 };
    private static readonly int[] _deliveredBoth = new[] { 1, 2 };
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "UnityKits.SaveData.Tests_" + Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private TestSaveSession CreateSession(out IDoc<SamplePlayerData> player, out IBag<string, SampleItem> items)
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);
        return session;
    }

    [Test]
    public async Task LoadAsync_NoSave_ReturnsNotFoundAndKeepsInitialValues()
    {
        var session = CreateSession(out var player, out var items);

        var result = await session.LoadAsync();

        Assert.That(result.Found, Is.False);
        Assert.That(session.IsLoaded, Is.True);
        Assert.That(player.Value.Level, Is.EqualTo(1));
        Assert.That(items.Snapshot.Count, Is.EqualTo(0));
        Assert.That(session.IsDirty, Is.False);
    }

    [Test]
    public async Task CommitAsync_ThenLoadAsync_OnSeparateSession_RestoresBothDocuments()
    {
        var writer = CreateSession(out var player, out var items);
        player.Update(_ => new SamplePlayerData(42, "Saved"));
        items.Upsert(new SampleItem("sword", 3));
        Assert.That(writer.IsDirty, Is.True);
        await writer.CommitAsync();
        Assert.That(writer.IsDirty, Is.False);

        var reader = CreateSession(out var player2, out var items2);
        var result = await reader.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(player2.Value, Is.EqualTo(new SamplePlayerData(42, "Saved")));
        Assert.That(items2.TryGetValue("sword", out var sword), Is.True);
        Assert.That(sword, Is.EqualTo(new SampleItem("sword", 3)));
        Assert.That(reader.IsDirty, Is.False);
    }

    [Test]
    public async Task LoadAsync_ReadsCollectionSerializedInLegacyDictionaryFormat()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var legacyItems = new Dictionary<string, SampleItem>
        {
            ["sword"] = new SampleItem("sword", 3),
            ["shield"] = new SampleItem("shield", 1),
        };
        var bundle = new SaveBundle(
            SaveSession.CurrentFormatVersion,
            new Dictionary<string, byte[]>
            {
                ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "Legacy")),
                ["items"] = MemoryPackSerializer.Serialize(legacyItems),
            }
        );
        await backend.WriteAsync(bundle);

        var reader = CreateSession(out var player, out var items);
        var result = await reader.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(1, "Legacy")));
        Assert.That(items.Snapshot.Count, Is.EqualTo(2));
        Assert.That(items.TryGetValue("sword", out var sword), Is.True);
        Assert.That(sword, Is.EqualTo(new SampleItem("sword", 3)));
        Assert.That(items.TryGetValue("shield", out var shield), Is.True);
        Assert.That(shield, Is.EqualTo(new SampleItem("shield", 1)));
    }

    [Test]
    public async Task CommitAsync_WhenNotDirty_IsNoOp()
    {
        var session = CreateSession(out _, out _);
        await session.CommitAsync();
        Assert.That(File.Exists(Path.Combine(_directory, "manifest.bin")), Is.False);
    }

    [Test]
    public async Task LoadAsync_DoesNotRaiseDocumentChanged()
    {
        var writer = CreateSession(out var player, out var items);
        player.Update(_ => new SamplePlayerData(5, "X"));
        items.Upsert(new SampleItem("a", 1));
        await writer.CommitAsync();

        var reader = CreateSession(out var player2, out var items2);
        var playerChanges = 0;
        var itemChanges = 0;
        player2.Changed += _ => playerChanges++;
        items2.Changed += _ => itemChanges++;
        var loadedEvents = 0;
        reader.Loaded += () => loadedEvents++;

        await reader.LoadAsync();

        Assert.That(playerChanges, Is.EqualTo(0));
        Assert.That(itemChanges, Is.EqualTo(0));
        Assert.That(loadedEvents, Is.EqualTo(1));
        Assert.That(player2.Value.Level, Is.EqualTo(5));
    }

    [Test]
    public async Task CommitAsync_RaisesCommitted()
    {
        var session = CreateSession(out var player, out _);
        var committed = 0;
        session.Committed += () => committed++;
        player.Update(p => p with { Level = 2 });
        await session.CommitAsync();
        Assert.That(committed, Is.EqualTo(1));
    }

    [Test]
    public async Task DirtyChanged_FiresOnUpdateAndCommit()
    {
        var session = CreateSession(out var player, out _);
        var flags = new System.Collections.Generic.List<bool>();
        session.DirtyChanged += flags.Add;

        player.Update(p => p with { Level = 2 });
        Assert.That(flags, Is.EqualTo(_expected));

        await session.CommitAsync();
        Assert.That(flags, Is.EqualTo(_expected2));
    }

    [Test]
    public async Task CommitAsync_InvalidDirectory_ThrowsInsteadOfSwallowing()
    {
        var blockerPath = Path.Combine(
            Path.GetTempPath(),
            "UnityKits.SaveData.Tests_blocker_" + Guid.NewGuid().ToString("N")
        );
        await File.WriteAllBytesAsync(blockerPath, new byte[] { 0 });
        try
        {
            var session = new TestSaveSession(
                new DirectorySaveBackend(Path.Combine(blockerPath, "sub"), NullLogger<DirectorySaveBackend>.Instance)
            );
            var store = session.AddDocument("player", () => new SamplePlayerData(1, "X"));
            store.Update(p => p with { Level = 2 });

            Assert.CatchAsync<IOException>(async () => await session.CommitAsync());
        }
        finally
        {
            File.Delete(blockerPath);
        }
    }

    [Test]
    public void AddDocument_DuplicateKey_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        session.AddDocument("player", () => new SamplePlayerData(1, "A"));
        Assert.Throws<InvalidOperationException>(() =>
            session.AddDocument("player", () => new SamplePlayerData(1, "B"))
        );
    }

    [Test]
    public void Constructor_NullBackend_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new TestSaveSession(null!));
    }

    [Test]
    public void AddDocument_EmptyKey_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.Throws<ArgumentException>(() => session.AddDocument("", () => new SamplePlayerData(1, "A")));
        Assert.Throws<ArgumentException>(() => session.AddDocument(null!, () => new SamplePlayerData(1, "A")));
    }

    [Test]
    public void AddDocument_NullFactory_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.Throws<ArgumentNullException>(() => session.AddDocument<SamplePlayerData>("player", null!));
    }

    [Test]
    public void AddCollection_NullKeySelector_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.Throws<ArgumentNullException>(() => session.AddCollection<string, SampleItem>("items", null!));
    }

    [Test]
    public void AddCollection_DuplicateKey_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        session.AddDocument("shared", () => new SamplePlayerData(1, "A"));
        Assert.Throws<InvalidOperationException>(() =>
            session.AddCollection<string, SampleItem>("shared", i => i.ItemId)
        );
    }

    [Test]
    public void AddValidator_Null_Throws()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.Throws<ArgumentNullException>(() => session.AddValidator((ISaveValidator)null!));
        Assert.Throws<ArgumentNullException>(() => session.AddValidator((Action<ISaveSession>)null!));
    }

    [Test]
    public async Task CommitAsync_UpdateDuringCommit_RemainsDirty()
    {
        var session = CreateSession(out var player, out _);
        player.Update(p => p with { Level = 2 });

        await session.CommitAsync();
        player.Update(p => p with { Level = 3 });
        Assert.That(session.IsDirty, Is.True);
    }

    [Test]
    public async Task SlotSaveBackend_IsolatesSlots()
    {
        var slot0 = new TestSaveSession(new SlotSaveBackend(_directory, 0, NullLogger<DirectorySaveBackend>.Instance));
        var p0 = slot0.AddDocument("player", () => new SamplePlayerData(1, "A"));
        p0.Update(_ => new SamplePlayerData(10, "Slot0"));
        await slot0.CommitAsync();

        var slot1 = new TestSaveSession(new SlotSaveBackend(_directory, 1, NullLogger<DirectorySaveBackend>.Instance));
        var p1 = slot1.AddDocument("player", () => new SamplePlayerData(1, "B"));
        p1.Update(_ => new SamplePlayerData(20, "Slot1"));
        await slot1.CommitAsync();

        var read0 = new TestSaveSession(new SlotSaveBackend(_directory, 0, NullLogger<DirectorySaveBackend>.Instance));
        var r0 = read0.AddDocument("player", () => new SamplePlayerData(0, ""));
        await read0.LoadAsync();
        Assert.That(r0.Value.Level, Is.EqualTo(10));

        var read1 = new TestSaveSession(new SlotSaveBackend(_directory, 1, NullLogger<DirectorySaveBackend>.Instance));
        var r1 = read1.AddDocument("player", () => new SamplePlayerData(0, ""));
        await read1.LoadAsync();
        Assert.That(r1.Value.Level, Is.EqualTo(20));
    }

    [Test]
    public async Task CommitAsync_DirtyOnlySerialize_CleanDocumentReusesCache()
    {
        var writer = CreateSession(out var player, out var items);
        player.Update(_ => new SamplePlayerData(1, "A"));
        items.Upsert(new SampleItem("sword", 1));
        await writer.CommitAsync();

        player.Update(p => p with { Level = 99 });
        await writer.CommitAsync();

        var reader = CreateSession(out var player2, out var items2);
        await reader.LoadAsync();
        Assert.That(player2.Value.Level, Is.EqualTo(99));
        Assert.That(items2["sword"].Count, Is.EqualTo(1));
    }

    [Test]
    public void SuppressNotifications_DefersChangedAndDirtyChanged_UntilDispose()
    {
        var session = CreateSession(out var player, out var items);
        var playerChanges = 0;
        var itemChanges = 0;
        var dirtyFlags = new System.Collections.Generic.List<bool>();
        player.Changed += _ => playerChanges++;
        items.Changed += _ => itemChanges++;
        session.DirtyChanged += dirtyFlags.Add;

        using (session.SuppressNotifications())
        {
            player.Update(p => p with { Level = 5 });
            player.Update(p => p with { Level = 6 });
            items.Upsert(new SampleItem("a", 1));
            Assert.That(playerChanges, Is.EqualTo(0));
            Assert.That(itemChanges, Is.EqualTo(0));
            Assert.That(dirtyFlags, Is.Empty);
            Assert.That(session.IsDirty, Is.True);
        }

        Assert.That(playerChanges, Is.EqualTo(1)); // まとめられています
        Assert.That(itemChanges, Is.EqualTo(1));
        Assert.That(dirtyFlags, Is.EqualTo(_expected));
        Assert.That(player.Value.Level, Is.EqualTo(6));
    }

    [Test]
    public void SuppressNotifications_ConsecutiveUpsertsOfSameKey_CoalesceIntoOneChange()
    {
        var session = CreateSession(out _, out var items);
        items.Upsert(new SampleItem("sword", 1));

        var changes = new List<BagChange<string, SampleItem>>();
        items.Changed += change => changes.Add(change);

        using (session.SuppressNotifications())
        {
            items.Upsert(new SampleItem("sword", 2));
            items.Upsert(new SampleItem("sword", 3));
            items.Upsert(new SampleItem("sword", 4));
            Assert.That(changes, Is.Empty);
        }

        Assert.That(changes, Has.Count.EqualTo(1));
        Assert.That(changes[0].Kind, Is.EqualTo(PlayerDataChangeKind.Upserted));
        Assert.That(
            changes[0].Previous,
            Is.EqualTo(new SampleItem("sword", 1)),
            "Previous is the value from before the first coalesced upsert"
        );
        Assert.That(changes[0].Value, Is.EqualTo(new SampleItem("sword", 4)), "Value is the latest coalesced upsert");
    }

    [Test]
    public void SuppressNotifications_ChangeArrivingDuringFlush_IsDeferredToNextCycle()
    {
        var session = CreateSession(out _, out var items);
        var delivered = new List<int>();
        var flushStarted = new ManualResetEventSlim(false);
        var releaseFlush = new ManualResetEventSlim(false);
        items.Changed += change =>
        {
            lock (delivered)
                delivered.Add(change.Value?.Count ?? -1);
            if (change.Value is { Count: 1 })
            {
                flushStarted.Set();
                releaseFlush.Wait(TimeSpan.FromSeconds(30));
            }
        };

        var scope = session.SuppressNotifications();
        items.Upsert(new SampleItem("sword", 1));
        var flushTask = Task.Run(() => scope.Dispose());
        try
        {
            Assert.That(flushStarted.Wait(TimeSpan.FromSeconds(30)), Is.True, "the first flush must start delivering");

            var secondScope = session.SuppressNotifications();
            items.Upsert(new SampleItem("sword", 2));
            lock (delivered)
                Assert.That(
                    delivered,
                    Is.EqualTo(_deliveredFirst),
                    "a change arriving while a flush is in progress must not join that flush"
                );

            secondScope.Dispose();
            lock (delivered)
                Assert.That(
                    delivered,
                    Is.EqualTo(_deliveredBoth),
                    "the deferred change is delivered by the next suppression cycle"
                );
        }
        finally
        {
            releaseFlush.Set();
            flushTask.GetAwaiter().GetResult();
        }

        lock (delivered)
            Assert.That(delivered, Is.EqualTo(_deliveredBoth), "the deferred change must not be delivered twice");
    }

    [Test]
    public void SuppressNotifications_Nested_OnlyFlushesOnOuterDispose()
    {
        var session = CreateSession(out var player, out _);
        var playerChanges = 0;
        player.Changed += _ => playerChanges++;

        using (session.SuppressNotifications())
        {
            player.Update(p => p with { Level = 2 });
            using (session.SuppressNotifications())
            {
                player.Update(p => p with { Level = 3 });
                Assert.That(playerChanges, Is.EqualTo(0));
            }
            Assert.That(playerChanges, Is.EqualTo(0));
            player.Update(p => p with { Level = 4 });
        }

        Assert.That(playerChanges, Is.EqualTo(1));
        Assert.That(player.Value.Level, Is.EqualTo(4));
    }

    [Test]
    public void SuppressNotifications_DoubleDisposeOfSameScope_IsIdempotent()
    {
        var session = CreateSession(out var player, out _);
        var playerChanges = 0;
        player.Changed += _ => playerChanges++;

        var scope = session.SuppressNotifications();
        player.Update(p => p with { Level = 2 });
        scope.Dispose();
        Assert.That(playerChanges, Is.EqualTo(1));

        scope.Dispose(); // 同じコピーを2回目に破棄しても、何も起きません
        Assert.That(playerChanges, Is.EqualTo(1));
    }

    [Test]
    public void SuppressNotifications_DisposeOfCopiedScope_Throws()
    {
        var session = CreateSession(out _, out _);
        var scope = session.SuppressNotifications();
        var copy = scope;
        scope.Dispose();

        Assert.Throws<InvalidOperationException>(() => copy.Dispose());
    }

    [Test]
    public void DefaultSuppressionScope_Dispose_IsNoOp()
    {
        Assert.DoesNotThrow(() => default(SuppressionScope).Dispose());
    }

    [Test]
    public void CommitAsync_ValidatorFailure_ThrowsAndDoesNotWrite()
    {
        var session = CreateSession(out var player, out _);
        session.AddValidator(_ => throw new SaveValidationException("nope"));
        player.Update(p => p with { Level = 2 });

        Assert.ThrowsAsync<SaveValidationException>(async () => await session.CommitAsync());
        Assert.That(File.Exists(Path.Combine(_directory, "manifest.bin")), Is.False);
        Assert.That(session.IsDirty, Is.True);
    }

    [Test]
    public void CommitAsync_IValidatableFailure_ThrowsAndDoesNotWrite()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        var doc = session.AddDocument("guarded", () => new GuardedData(1));
        doc.Update(_ => new GuardedData(-1));

        Assert.ThrowsAsync<SaveValidationException>(async () => await session.CommitAsync());
        Assert.That(File.Exists(Path.Combine(_directory, "manifest.bin")), Is.False);
    }

    [Test]
    public void CommitAsync_CollectionIValidatableFailure_ThrowsAndDoesNotWrite()
    {
        var session = new TestSaveSession(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        var bag = session.AddCollection<string, GuardedItem>("guarded", g => g.Id);
        bag.Upsert(new GuardedItem("ok", 1));
        bag.Upsert(new GuardedItem("bad", -1));

        Assert.ThrowsAsync<SaveValidationException>(async () => await session.CommitAsync());
        Assert.That(File.Exists(Path.Combine(_directory, "manifest.bin")), Is.False);
        Assert.That(session.IsDirty, Is.True);
    }

    [Test]
    public async Task LoadAsync_MissingDocumentKeyInSave_KeepsInitialAndStaysClean()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var bundle = new SaveBundle(
            SaveSession.CurrentFormatVersion,
            new Dictionary<string, byte[]>
            {
                ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(7, "OnlyPlayer")),
            }
        );
        await backend.WriteAsync(bundle);

        var session = CreateSession(out var player, out var items);
        var result = await session.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(7, "OnlyPlayer")));
        Assert.That(items.Count, Is.EqualTo(0));
        Assert.That(session.IsDirty, Is.False);
    }

    [Test]
    public async Task LoadAsync_UnregisteredDocumentKeys_AreIgnored()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var bundle = new SaveBundle(
            SaveSession.CurrentFormatVersion,
            new Dictionary<string, byte[]>
            {
                ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(3, "P")),
                ["items"] = MemoryPackSerializer.Serialize(
                    new Dictionary<string, SampleItem> { ["sword"] = new SampleItem("sword", 1) }
                ),
                ["future_feature"] = new byte[] { 1, 2, 3 },
            }
        );
        await backend.WriteAsync(bundle);

        var reader = CreateSession(out var player, out var items);
        var result = await reader.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(player.Value.Level, Is.EqualTo(3));
        Assert.That(items.TryGetValue("sword", out _), Is.True);
        Assert.That(reader.IsDirty, Is.False);
    }

    [Test]
    public async Task CommitAsync_MultipleDirtyDocuments_RoundTrips()
    {
        var writer = CreateSession(out var player, out var items);
        player.Update(_ => new SamplePlayerData(11, "Multi"));
        items.Upsert(new SampleItem("a", 1));
        items.Upsert(new SampleItem("b", 2));
        await writer.CommitAsync();

        var reader = CreateSession(out var player2, out var items2);
        await reader.LoadAsync();
        Assert.That(player2.Value, Is.EqualTo(new SamplePlayerData(11, "Multi")));
        Assert.That(items2.Snapshot.Count, Is.EqualTo(2));
        Assert.That(items2["b"].Count, Is.EqualTo(2));
    }

    [Test]
    public async Task LoadAsync_AppliesMigrationsInOrder()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["legacy_player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(9, "Legacy")),
                }
            )
        );

        var migrations = new ISaveMigration[]
        {
            new RenameDocumentMigration(fromVersion: 0, toVersion: 1, fromKey: "legacy_player", toKey: "player"),
        };
        var session = new TestSaveSession(backend, migrations);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));

        var result = await session.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(result.FormatVersion, Is.EqualTo(1));
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(9, "Legacy")));
    }

    [Test]
    public async Task LoadAsync_MigrationMutatingInputBundleInPlace_IsApplied()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["legacy_player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(9, "Legacy")),
                }
            )
        );

        var migrations = new ISaveMigration[]
        {
            new InPlaceRenameDocumentMigration(fromVersion: 0, toVersion: 1, fromKey: "legacy_player", toKey: "player"),
        };
        var session = new TestSaveSession(backend, migrations);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));

        var result = await session.LoadAsync();

        Assert.That(result.Found, Is.True);
        Assert.That(
            player.Value,
            Is.EqualTo(new SamplePlayerData(9, "Legacy")),
            "a migration that rewrites the input bundle's dictionary in place must have its result applied"
        );
    }

    [Test]
    public async Task LoadAsync_FutureFormatVersion_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion + 1,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "X")),
                }
            )
        );

        var session = CreateSession(out _, out _);
        Assert.ThrowsAsync<InvalidDataException>(async () => await session.LoadAsync());
    }

    [Test]
    public async Task LoadAsync_MissingMigration_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "X")),
                }
            )
        );

        var session = CreateSession(out _, out _);
        Assert.ThrowsAsync<InvalidDataException>(async () => await session.LoadAsync());
    }

    [Test]
    public async Task LoadAsync_MigrationReturningNull_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "X")),
                }
            )
        );

        var session = new TestSaveSession(backend, new[] { new NullMigration(0, 1) });
        session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await session.LoadAsync());
    }

    [Test]
    public async Task LoadAsync_MigrationWrongToVersion_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "X")),
                }
            )
        );

        var session = new TestSaveSession(backend, new[] { new WrongVersionMigration(0, 1) });
        session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        Assert.ThrowsAsync<InvalidOperationException>(async () => await session.LoadAsync());
    }

    [Test]
    public async Task CommitAsync_AfterLoad_ThenModify_OnlyNewChangesAreDirty()
    {
        var writer = CreateSession(out var player, out var items);
        player.Update(_ => new SamplePlayerData(5, "A"));
        items.Upsert(new SampleItem("sword", 1));
        await writer.CommitAsync();

        var session = CreateSession(out var player2, out var items2);
        await session.LoadAsync();
        Assert.That(session.IsDirty, Is.False);

        items2.Upsert(new SampleItem("sword", 9));
        Assert.That(session.IsDirty, Is.True);
        await session.CommitAsync();
        Assert.That(session.IsDirty, Is.False);

        var reader = CreateSession(out var player3, out var items3);
        await reader.LoadAsync();
        Assert.That(player3.Value.Level, Is.EqualTo(5));
        Assert.That(items3["sword"].Count, Is.EqualTo(9));
    }

    [Test]
    public async Task DisposeAsync_Completes()
    {
        var session = CreateSession(out _, out _);
        await session.DisposeAsync();
    }

    [Test]
    public async Task DisposeAsync_IsIdempotent()
    {
        var session = CreateSession(out _, out _);
        await session.DisposeAsync();
        await session.DisposeAsync();
    }

    [Test]
    public async Task LoadAsync_CorruptedDocumentBytes_ThrowsAndDoesNotPartiallyApply()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(99, "CorruptTest")),
                    ["items"] = new byte[] { 0xFF, 0xFF, 0xFF },
                }
            )
        );

        var session = CreateSession(out var player, out var items);
        Assert.ThrowsAsync<MemoryPackSerializationException>(async () => await session.LoadAsync());
        Assert.That(session.IsLoaded, Is.False);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(1, "New")));
        Assert.That(items.Count, Is.EqualTo(0));
    }

    [Test]
    public void SuppressNotifications_ExceptionInsideScope_RestoresDepthAndResumesNotifications()
    {
        var session = CreateSession(out var player, out _);
        var changes = 0;
        player.Changed += _ => changes++;

        Assert.Throws<InvalidOperationException>(() =>
        {
            using (session.SuppressNotifications())
            {
                player.Update(p => p with { Level = 2 });
                throw new InvalidOperationException("boom");
            }
        });

        Assert.That(changes, Is.EqualTo(1));
        player.Update(p => p with { Level = 3 });
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void Constructor_InvalidMigrations_ThrowsArgumentException()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.Throws<ArgumentException>(() => new TestSaveSession(backend, new ISaveMigration[] { null! }));
        Assert.Throws<ArgumentException>(() =>
            new TestSaveSession(backend, new ISaveMigration[] { new StuckMigration(-1, 0) })
        );
        Assert.Throws<ArgumentException>(() =>
            new TestSaveSession(
                backend,
                new ISaveMigration[]
                {
                    new RenameDocumentMigration(0, 1, "a", "b"),
                    new RenameDocumentMigration(0, 1, "c", "d"),
                }
            )
        );
    }

    [Test]
    public async Task LoadAsync_MigrationToVersionExceedsCurrentFormatVersion_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(1, "X")),
                }
            )
        );

        var session = new TestSaveSession(
            backend,
            new ISaveMigration[]
            {
                new RenameDocumentMigration(0, SaveSession.CurrentFormatVersion + 1, "legacy", "player"),
            }
        );
        session.AddDocument("player", () => new SamplePlayerData(1, "New"));

        Assert.ThrowsAsync<InvalidOperationException>(async () => await session.LoadAsync());
    }

    [Test]
    public async Task CommitAsync_ConcurrentCollectionWrites_DoesNotThrowOrCorrupt()
    {
        const int keyCount = 200;
        var writer = CreateSession(out _, out var items);
        for (var i = 0; i < keyCount; i++)
            items.Upsert(new SampleItem("item" + i, i));
        await writer.CommitAsync();

        using var cts = new CancellationTokenSource();
        var writerTask = Task.Run(() =>
        {
            var i = 0;
            while (!cts.IsCancellationRequested)
            {
                items.Upsert(new SampleItem("item" + (i % keyCount), i));
                i++;
            }
        });

        try
        {
            for (var c = 0; c < 20; c++)
                await writer.CommitAsync();
        }
        finally
        {
            cts.Cancel();
            await writerTask;
        }

        var reader = CreateSession(out _, out var readItems);
        var result = await reader.LoadAsync();
        Assert.That(result.Found, Is.True);
        Assert.That(readItems.Snapshot.Count, Is.EqualTo(keyCount));
    }

    [Test]
    public async Task DirectorySaveBackend_EmptyManifest_RoundTrips()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var bundle = new SaveBundle(1, new Dictionary<string, byte[]>());
        await backend.WriteAsync(bundle);

        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.FormatVersion, Is.EqualTo(1));
        Assert.That(result.Documents.Count, Is.EqualTo(0));
    }

    [Test]
    public async Task DirectorySaveBackend_MultiByteUtf8Keys_RoundTrip()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]>
        {
            ["プレイヤー"] = new byte[] { 1, 2, 3 },
            ["アイテム袋"] = new byte[] { 4, 5, 6, 7 },
            ["🎮emoji"] = new byte[] { 8 }, // サロゲートペアです。UTF-8 のバイト数の数え方と、書き込みの境目に負荷をかけます
        };
        var bundle = new SaveBundle(1, documents);
        await backend.WriteAsync(bundle);

        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents.Count, Is.EqualTo(3));
        Assert.That(result.Documents["プレイヤー"], Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(result.Documents["アイテム袋"], Is.EqualTo(new byte[] { 4, 5, 6, 7 }));
        Assert.That(result.Documents["🎮emoji"], Is.EqualTo(new byte[] { 8 }));
    }

    private sealed class GuardedData : IValidatable
    {
        public GuardedData(int value) => Value = value;

        public int Value { get; }

        public void Validate()
        {
            if (Value < 0)
                throw new SaveValidationException("Value must be non-negative.");
        }
    }

    private sealed class GuardedItem : IValidatable
    {
        public GuardedItem(string id, int value)
        {
            Id = id;
            Value = value;
        }

        public string Id { get; }
        public int Value { get; }

        public void Validate()
        {
            if (Value < 0)
                throw new SaveValidationException("Item value must be non-negative.");
        }
    }

    private sealed class RenameDocumentMigration : ISaveMigration
    {
        private readonly string _fromKey;
        private readonly string _toKey;

        public RenameDocumentMigration(int fromVersion, int toVersion, string fromKey, string toKey)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
            _fromKey = fromKey;
            _toKey = toKey;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle)
        {
            var docs = new Dictionary<string, byte[]>(bundle.Documents);
            if (docs.TryGetValue(_fromKey, out var bytes))
            {
                docs.Remove(_fromKey);
                docs[_toKey] = bytes;
            }
            return new SaveBundle(ToVersion, docs);
        }
    }

    private sealed class InPlaceRenameDocumentMigration : ISaveMigration
    {
        private readonly string _fromKey;
        private readonly string _toKey;

        public InPlaceRenameDocumentMigration(int fromVersion, int toVersion, string fromKey, string toKey)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
            _fromKey = fromKey;
            _toKey = toKey;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle)
        {
            var documents = (Dictionary<string, byte[]>)bundle.Documents;
            if (documents.TryGetValue(_fromKey, out var bytes))
            {
                documents.Remove(_fromKey);
                documents[_toKey] = bytes;
            }
            return new SaveBundle(ToVersion, documents);
        }
    }

    private sealed class NullMigration : ISaveMigration
    {
        public NullMigration(int fromVersion, int toVersion)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle) => null!;
    }

    private sealed class WrongVersionMigration : ISaveMigration
    {
        public WrongVersionMigration(int fromVersion, int toVersion)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle) =>
            new SaveBundle(FromVersion, new Dictionary<string, byte[]>(bundle.Documents));
    }

    [Test]
    public async Task CommitAsync_OverlappingCommits_DiskEndsWithLatestValue()
    {
        var backend = new DelayFirstWriteBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));

        player.Update(_ => new SamplePlayerData(2, "First"));
        var firstCommit = session.CommitAsync().AsTask();
        await backend.FirstWriteStarted.Task;
        player.Update(_ => new SamplePlayerData(3, "Second"));
        var secondCommit = session.CommitAsync().AsTask();

        await Task.WhenAll(firstCommit, secondCommit);

        var reader = CreateSession(out var player2, out _);
        await reader.LoadAsync();
        Assert.That(player2.Value, Is.EqualTo(new SamplePlayerData(3, "Second")));
        Assert.That(session.IsDirty, Is.False);
    }

    [Test]
    public void CommitAsync_ValidatorMutatesDocumentToInvalid_ThrowsAndDoesNotWrite()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var session = new TestSaveSession(backend);
        var doc = session.AddDocument("guarded", () => new GuardedPlayerData(1));
        var mutated = false;
        session.AddValidator(_ =>
        {
            if (mutated)
                return;
            mutated = true;
            doc.Update(_ => new GuardedPlayerData(-1));
        });
        doc.Update(_ => new GuardedPlayerData(5));

        Assert.ThrowsAsync<SaveValidationException>(async () => await session.CommitAsync());
        Assert.That(File.Exists(Path.Combine(_directory, "current.bin")), Is.False);
    }

    [Test]
    public async Task CommitAsync_PersistentConflict_FailsInsteadOfWritingUnverifiedState()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var session = new TestSaveSession(backend);
        var doc = session.AddDocument("conflict", () => new ConflictInducingData { Value = 1 });
        doc.Update(_ => new ConflictInducingData { Value = 2 });

        ConflictInducingData.ValidateHook = () =>
            doc.Update(current => new ConflictInducingData { Value = current.Value + 1 });
        try
        {
            Assert.ThrowsAsync<InvalidOperationException>(async () => await session.CommitAsync());
        }
        finally
        {
            ConflictInducingData.ValidateHook = null;
        }

        Assert.That(session.IsDirty, Is.True);
        Assert.That(
            await backend.ReadAsync(),
            Is.Null,
            "a commit that could not verify its snapshot must not write anything"
        );
    }

    [Test]
    public async Task CommitAsync_UnknownDocumentsFromLoad_ArePreserved()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(3, "P")),
                    ["future_feature"] = new byte[] { 1, 2, 3 },
                }
            )
        );

        var session = CreateSession(out var player, out _);
        await session.LoadAsync();
        player.Update(p => p with { Level = 4 });
        await session.CommitAsync();

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["future_feature"], Is.EqualTo(new byte[] { 1, 2, 3 }));
        var check = CreateSession(out var player2, out _);
        await check.LoadAsync();
        Assert.That(player2.Value.Level, Is.EqualTo(4));
    }

    [Test]
    public async Task CommitAsync_UnknownDocumentRemovedByMigration_IsNotPreserved()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                0,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(3, "P")),
                    ["future_feature"] = new byte[] { 1, 2, 3 },
                }
            )
        );

        var session = new TestSaveSession(
            backend,
            new ISaveMigration[] { new RemovingMigration(0, 1, "future_feature") }
        );
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        await session.LoadAsync();
        player.Update(p => p with { Level = 4 });
        await session.CommitAsync();

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents.ContainsKey("future_feature"), Is.False);
    }

    [Test]
    public void Constructor_NonAdvancingMigration_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.Throws<ArgumentException>(() =>
            new TestSaveSession(backend, new ISaveMigration[] { new StuckMigration(0, 0) })
        );
        Assert.Throws<ArgumentException>(() =>
            new TestSaveSession(backend, new ISaveMigration[] { new StuckMigration(1, 0) })
        );
    }

    private sealed class StuckMigration : ISaveMigration
    {
        public StuckMigration(int fromVersion, int toVersion)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle) => bundle;
    }

    private sealed class RemovingMigration : ISaveMigration
    {
        private readonly string _key;

        public RemovingMigration(int fromVersion, int toVersion, string key)
        {
            FromVersion = fromVersion;
            ToVersion = toVersion;
            _key = key;
        }

        public int FromVersion { get; }
        public int ToVersion { get; }

        public SaveBundle Migrate(SaveBundle bundle)
        {
            var documents = new Dictionary<string, byte[]>(bundle.Documents);
            documents.Remove(_key);
            return new SaveBundle(ToVersion, documents);
        }
    }

    private sealed class DelayFirstWriteBackend : ISaveBackend
    {
        private readonly ISaveBackend _inner;
        private int _writes;

        public DelayFirstWriteBackend(ISaveBackend inner) => _inner = inner;

        public TaskCompletionSource<bool> FirstWriteStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(cancellationToken);

        public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _writes) == 1)
            {
                FirstWriteStarted.TrySetResult(true);
                await Task.Delay(300, cancellationToken);
            }
            await _inner.WriteAsync(bundle, cancellationToken);
        }
    }

    [Test]
    public async Task DisposeAsync_WithQueuedCanceledWaiterAndDoubleDispose_DrainsWithNoReleaseException()
    {
        var backend = new GatedBackend(SaveBackend.InMemory());
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "Init"));
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);

        player.Update(p => p with { Level = 2 });
        var firstCommit = session.CommitAsync().AsTask();
        await backend.WriteEntered.Task;

        using var waiterCts = new CancellationTokenSource();
        var secondCommit = session.CommitAsync(waiterCts.Token).AsTask();
        await Task.Delay(20);

        var dispose1 = session.DisposeAsync().AsTask();
        var dispose2 = session.DisposeAsync().AsTask();

        Assert.That(dispose1.IsCompleted, Is.False);
        Assert.That(dispose2.IsCompleted, Is.False);

        Assert.Throws<ObjectDisposedException>(() => player.Update(p => p with { Level = 3 }));
        Assert.Throws<ObjectDisposedException>(() => items.Upsert(new SampleItem("sword", 1)));
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await session.LoadAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await session.ReloadDiscardingChangesAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await session.CommitAsync());

        waiterCts.Cancel();
        Assert.CatchAsync<OperationCanceledException>(async () => await secondCommit);

        backend.ReleaseWrite.TrySetResult(true);
        await firstCommit;
        await Task.WhenAll(dispose1, dispose2);
        await session.DisposeAsync();
    }

    [Test]
    public async Task DisposeAsync_AutoCommitFailure_ReturnsSameExceptionToAllCallers()
    {
        var session = new AutoCommitTestSaveSession(SaveBackend.InMemory());
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "Init"));
        session.AddValidator(_ => throw new SaveValidationException("auto-commit blocked"));
        player.Update(p => p with { Level = 2 });

        var dispose1 = session.DisposeAsync().AsTask();
        var dispose2 = session.DisposeAsync().AsTask();

        var ex1 = Assert.ThrowsAsync<SaveValidationException>(async () => await dispose1);
        var ex2 = Assert.ThrowsAsync<SaveValidationException>(async () => await dispose2);
        var ex3 = Assert.ThrowsAsync<SaveValidationException>(async () => await session.DisposeAsync());

        Assert.That(ex1, Is.SameAs(ex2));
        Assert.That(ex1, Is.SameAs(ex3));
    }

    [Test]
    public void LoadAsync_WhenDirty_ThrowsInvalidOperationExceptionAndPreservesUnsavedChanges()
    {
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "Init"));
        player.Update(_ => new SamplePlayerData(9, "Unsaved"));

        Assert.ThrowsAsync<InvalidOperationException>(async () => await session.LoadAsync());
        Assert.That(session.IsDirty, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(9, "Unsaved")));
    }

    [TestCase("notfound")]
    [TestCase("partial")]
    [TestCase("full")]
    public async Task LoadAsync_ConcurrentMutationDuringRead_NeverOverwritesOrMarksClean(string mode)
    {
        var inner = SaveBackend.InMemory();
        if (mode == "partial")
        {
            await inner.WriteAsync(
                new SaveBundle(
                    SaveSession.CurrentFormatVersion,
                    new Dictionary<string, byte[]>
                    {
                        ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(50, "Disk")),
                    }
                )
            );
        }
        else if (mode == "full")
        {
            await inner.WriteAsync(
                new SaveBundle(
                    SaveSession.CurrentFormatVersion,
                    new Dictionary<string, byte[]>
                    {
                        ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(50, "Disk")),
                        ["items"] = MemoryPackSerializer.Serialize(
                            new Dictionary<string, SampleItem> { ["disk_item"] = new SampleItem("disk_item", 7) }
                        ),
                    }
                )
            );
        }

        var backend = new GatedBackend(inner);
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "Init"));
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);

        var loadTask = session.LoadAsync().AsTask();
        await backend.ReadEntered.Task;

        player.Update(_ => new SamplePlayerData(77, "Concurrent"));
        items.Upsert(new SampleItem("live", 2));
        backend.ReleaseRead.TrySetResult(true);

        Assert.ThrowsAsync<InvalidOperationException>(async () => await loadTask);
        Assert.That(session.IsDirty, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(77, "Concurrent")));
        Assert.That(items.ContainsKey("live"), Is.True);
        Assert.That(items.ContainsKey("disk_item"), Is.False);
    }

    [Test]
    public async Task LoadAsync_ReloadWithMissingDocuments_ResetsDocToFactoryAndClearsBag()
    {
        var backend = SaveBackend.InMemory();
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(42, "Loaded")),
                    ["items"] = MemoryPackSerializer.Serialize(
                        new Dictionary<string, SampleItem> { ["sword"] = new SampleItem("sword", 3) }
                    ),
                }
            )
        );

        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "FactoryDefault"));
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);
        await session.LoadAsync();
        Assert.That(player.Value.Level, Is.EqualTo(42));
        Assert.That(items.Count, Is.EqualTo(1));

        await backend.WriteAsync(new SaveBundle(SaveSession.CurrentFormatVersion, new Dictionary<string, byte[]>()));
        await session.LoadAsync();

        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(1, "FactoryDefault")));
        Assert.That(items.Count, Is.EqualTo(0));
        Assert.That(session.IsDirty, Is.False);
    }

    [Test]
    public void CommitAsync_CrossValidatorInvalidatedByLaterMutation_WritesNothingAndThrowsValidation()
    {
        var backend = new CountingBackend(SaveBackend.InMemory());
        var session = new TestSaveSession(backend);
        var docA = session.AddDocument("a", () => new SamplePlayerData(1, "A"));
        var docB = session.AddDocument("b", () => new SamplePlayerData(1, "B"));
        var invalidatedOnce = false;

        session.AddValidator(_ =>
        {
            if (docB.Value.Level < 0)
                throw new SaveValidationException("docB must be non-negative.");
        });
        session.AddValidator(_ =>
        {
            if (!invalidatedOnce)
            {
                invalidatedOnce = true;
                docB.Update(_ => new SamplePlayerData(-5, "Invalidated"));
            }
        });

        docA.Update(_ => new SamplePlayerData(2, "Updated"));

        Assert.ThrowsAsync<SaveValidationException>(async () => await session.CommitAsync());
        Assert.That(backend.WriteCount, Is.EqualTo(0));
        Assert.That(session.IsDirty, Is.True);
    }

    [Test]
    public async Task CommitAsync_ParallelDelayedA_FaultedB_SyncCFailure_WaitsForABeforeReleaseAndWritesNothing()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var backend = new CountingBackend(SaveBackend.InMemory());
        var session = new TestSaveSession(backend);

        var aEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var aCompleted = 0;

        HookedValidatableData.ValidateHook = id =>
        {
            if (id == "A")
            {
                aEntered.TrySetResult(true);
                if (!releaseA.Task.Wait(timeout))
                    throw new TimeoutException("Timed out waiting to release task A.");
                Interlocked.Exchange(ref aCompleted, 1);
            }
            else if (id == "B")
            {
                bEntered.TrySetResult(true);
                throw new SaveValidationException("B failed in parallel task");
            }
            else if (id == "C")
            {
                cEntered.TrySetResult(true);
                throw new SaveValidationException("C failed synchronously");
            }
        };

        try
        {
            var docA = session.AddDocument("a", () => new HookedValidatableData { Id = "A", Value = 1 });
            var docB = session.AddDocument("b", () => new HookedValidatableData { Id = "B", Value = 1 });
            var docC = session.AddDocument("c", () => new HookedValidatableData { Id = "C", Value = 1 });

            docA.Update(_ => new HookedValidatableData { Id = "A", Value = 2 });
            docB.Update(_ => new HookedValidatableData { Id = "B", Value = 2 });

            var commitTask = session.CommitAsync().AsTask();
            await Task.WhenAll(aEntered.Task, bEntered.Task, cEntered.Task).WaitAsync(timeout);

            Assert.That(commitTask.IsCompleted, Is.False, "commit must not return or release gate before task A exits");
            Assert.That(Volatile.Read(ref aCompleted), Is.EqualTo(0));

            releaseA.TrySetResult(true);
            Assert.ThrowsAsync<SaveValidationException>(async () => await commitTask.WaitAsync(timeout));
            Assert.That(Volatile.Read(ref aCompleted), Is.EqualTo(1));
            Assert.That(backend.WriteCount, Is.EqualTo(0));
            Assert.That(session.IsDirty, Is.True);

            // After draining the failed parallel preparation, a subsequent valid commit must adopt the latest state.
            HookedValidatableData.ValidateHook = null;
            docC.Update(_ => new HookedValidatableData { Id = "C", Value = 3 });
            await session.CommitAsync().AsTask().WaitAsync(timeout);
            Assert.That(backend.WriteCount, Is.EqualTo(1));
            Assert.That(session.IsDirty, Is.False);

            var reader = new TestSaveSession(backend);
            var loadedA = reader.AddDocument("a", () => new HookedValidatableData { Id = "A", Value = 0 });
            var loadedC = reader.AddDocument("c", () => new HookedValidatableData { Id = "C", Value = 0 });
            await reader.LoadAsync().AsTask().WaitAsync(timeout);
            Assert.That(loadedA.Value.Value, Is.EqualTo(2));
            Assert.That(loadedC.Value.Value, Is.EqualTo(3));
        }
        finally
        {
            releaseA.TrySetResult(true);
            HookedValidatableData.ValidateHook = null;
        }
    }

    [Test]
    public async Task LoadAsync_PreparationFailureOnSecondDocument_PreservesAllPreviousState()
    {
        var backend = SaveBackend.InMemory();
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(10, "Original")),
                    ["items"] = MemoryPackSerializer.Serialize(
                        new Dictionary<string, SampleItem> { ["sword"] = new SampleItem("sword", 1) }
                    ),
                }
            )
        );

        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);
        await session.LoadAsync();

        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(99, "ShouldNotApply")),
                    ["items"] = new byte[] { 0xFF, 0xFF, 0xFF },
                }
            )
        );

        Assert.ThrowsAsync<MemoryPackSerializationException>(async () => await session.LoadAsync());
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(10, "Original")));
        Assert.That(items["sword"].Count, Is.EqualTo(1));
        Assert.That(session.IsLoaded, Is.True);
        Assert.That(session.LastLoadedFormatVersion, Is.EqualTo(SaveSession.CurrentFormatVersion));
        Assert.That(session.IsDirty, Is.False);
    }

    [Test]
    public async Task LoadAsync_SubscriberThrows_AppliesNewStateAndThrowsSaveNotificationException()
    {
        var backend = SaveBackend.InMemory();
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(42, "Loaded")),
                }
            )
        );

        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        var secondLoadedCalled = false;
        var dirtyObserved = new List<bool>();
        session.Loaded += () => throw new InvalidOperationException("loaded subscriber boom");
        session.Loaded += () => secondLoadedCalled = true;
        session.DirtyChanged += dirtyObserved.Add;

        var ex = Assert.ThrowsAsync<SaveNotificationException>(async () => await session.LoadAsync());
        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Operation, Is.EqualTo("Load"));
        Assert.That(ex.IsDirty, Is.False);
        Assert.That(ex.LoadResult, Is.EqualTo(new LoadResult(true, SaveSession.CurrentFormatVersion)));
        Assert.That(ex.InnerException, Is.TypeOf<InvalidOperationException>());
        Assert.That(secondLoadedCalled, Is.True);
        Assert.That(dirtyObserved, Is.EqualTo(_expectedFalse));
        Assert.That(session.IsLoaded, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(42, "Loaded")));
    }

    [Test]
    public async Task CommitAsync_MultipleSubscribersThrow_CommitsStateAndThrowsAggregateSaveNotificationException()
    {
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        player.Update(_ => new SamplePlayerData(5, "Committed"));

        session.Committed += () => throw new InvalidOperationException("commit subscriber 1");
        session.DirtyChanged += _ => throw new ArgumentException("dirty subscriber 2");

        var ex = Assert.ThrowsAsync<SaveNotificationException>(async () => await session.CommitAsync());
        Assert.That(ex, Is.Not.Null);
        Assert.That(ex!.Operation, Is.EqualTo("Commit"));
        Assert.That(ex.IsDirty, Is.False);
        Assert.That(ex.LoadResult, Is.Null);
        Assert.That(ex.InnerException, Is.TypeOf<AggregateException>());
        Assert.That(((AggregateException)ex.InnerException!).InnerExceptions, Has.Count.EqualTo(2));
        Assert.That(session.IsDirty, Is.False);

        var persisted = await backend.ReadAsync();
        Assert.That(persisted, Is.Not.Null);
    }

    [Test]
    public async Task ReloadDiscardingChangesAsync_SuccessDiscardsDirty_FailurePreservesDirty()
    {
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);

        player.Update(_ => new SamplePlayerData(10, "Saved"));
        items.Upsert(new SampleItem("sword", 2));
        await session.CommitAsync();

        player.Update(_ => new SamplePlayerData(99, "Dirty"));
        items.Upsert(new SampleItem("temp", 9));
        Assert.That(session.IsDirty, Is.True);

        await session.ReloadDiscardingChangesAsync();
        Assert.That(session.IsDirty, Is.False);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(10, "Saved")));
        Assert.That(items.ContainsKey("sword"), Is.True);
        Assert.That(items.ContainsKey("temp"), Is.False);

        player.Update(_ => new SamplePlayerData(77, "UnsavedBeforeCorrupt"));
        await backend.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(12, "NewDisk")),
                    ["items"] = new byte[] { 0xFF, 0xFF, 0xFF },
                }
            )
        );

        Assert.ThrowsAsync<MemoryPackSerializationException>(async () => await session.ReloadDiscardingChangesAsync());
        Assert.That(session.IsDirty, Is.True);
        Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(77, "UnsavedBeforeCorrupt")));
        Assert.That(items["sword"].Count, Is.EqualTo(2));
    }

    [Test]
    public async Task ReloadDiscardingChangesAsync_MutationAfterAcceptance_RejectsReloadAndPreservesNewChange()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var memory = SaveBackend.InMemory();
        var gated = new GatedBackend(memory);
        var session = new TestSaveSession(gated);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "Initial"));

        gated.ReleaseWrite.TrySetResult(true);
        player.Update(_ => new SamplePlayerData(10, "Saved"));
        await session.CommitAsync().AsTask().WaitAsync(timeout);

        player.Update(_ => new SamplePlayerData(20, "StaleDirty"));
        var reloadTask = session.ReloadDiscardingChangesAsync().AsTask();
        try
        {
            await gated.ReadEntered.Task.WaitAsync(timeout);

            // Mutations occurring after reload acceptance must not be silently discarded.
            player.Update(_ => new SamplePlayerData(30, "MutatedAfterAcceptance"));
            gated.ReleaseRead.TrySetResult(true);

            Assert.ThrowsAsync<InvalidOperationException>(async () => await reloadTask.WaitAsync(timeout));
            Assert.That(player.Value, Is.EqualTo(new SamplePlayerData(30, "MutatedAfterAcceptance")));
            Assert.That(session.IsDirty, Is.True);
        }
        finally
        {
            gated.ReleaseRead.TrySetResult(true);
        }
    }

    [Test]
    public async Task CommitAsync_ExternalVersionedBackendAdvance_ThrowsSaveGenerationConflictException()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));

        player.Update(_ => new SamplePlayerData(10, "Gen1"));
        await session.CommitAsync().AsTask().WaitAsync(timeout);

        var externalWriter = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await externalWriter.WriteAsync(
            new SaveBundle(
                SaveSession.CurrentFormatVersion,
                new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["player"] = MemoryPackSerializer.Serialize(new SamplePlayerData(20, "ExternalGen2")),
                }
            )
        );

        player.Update(_ => new SamplePlayerData(99, "LocalConflict"));
        var ex = Assert.ThrowsAsync<SaveGenerationConflictException>(async () =>
            await session.CommitAsync().AsTask().WaitAsync(timeout)
        );
        Assert.That(ex!.ExpectedGeneration, Is.EqualTo(1));
        Assert.That(ex.ActualGeneration, Is.EqualTo(2));
        Assert.That(session.IsDirty, Is.True);

        var latest = await externalWriter.ReadDetailedAsync();
        Assert.That(latest.Metadata!.Generation, Is.EqualTo(2));
        var storedPlayer = MemoryPackSerializer.Deserialize<SamplePlayerData>(latest.Bundle!.Documents["player"]);
        Assert.That(storedPlayer, Is.EqualTo(new SamplePlayerData(20, "ExternalGen2")));
    }

    [Test]
    public async Task CommitAsync_ReentrantMutationDuringCommittedEvent_DoesNotDeliverStaleDirtyFalse()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var player = session.AddDocument("player", () => new SamplePlayerData(1, "New"));
        var dirtyEvents = new List<bool>();

        session.DirtyChanged += dirtyEvents.Add;
        session.Committed += () => player.Update(_ => new SamplePlayerData(2, "ReentrantDirty"));

        player.Update(_ => new SamplePlayerData(1, "FirstDirty"));
        await session.CommitAsync().AsTask().WaitAsync(timeout);

        Assert.That(session.IsDirty, Is.True);
        Assert.That(dirtyEvents, Is.EqualTo(_expected));
    }

    [Test]
    public void ResetToDefaults_MultipleDocumentsAndSubscriberException_AppliesBatchAtomicallyAndIsolatesFailure()
    {
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var docA = session.AddDocument("a", () => new SamplePlayerData(0, "DefaultA"));
        var docB = session.AddDocument("b", () => new SamplePlayerData(0, "DefaultB"));

        docA.Update(_ => new SamplePlayerData(11, "ChangedA"));
        docB.Update(_ => new SamplePlayerData(22, "ChangedB"));

        SamplePlayerData? observedDocBInsideDocAChanged = null;
        var secondDocASubscriberCalled = false;
        var docBSubscriberCalled = false;

        docA.Changed += _ =>
        {
            observedDocBInsideDocAChanged = docB.Value;
            throw new InvalidOperationException("docA subscriber failed");
        };
        docA.Changed += _ => secondDocASubscriberCalled = true;
        docB.Changed += _ => docBSubscriberCalled = true;

        var ex = Assert.Throws<InvalidOperationException>(() => session.ResetToDefaults());
        Assert.That(ex!.Message, Is.EqualTo("docA subscriber failed"));
        Assert.That(observedDocBInsideDocAChanged, Is.EqualTo(new SamplePlayerData(0, "DefaultB")));
        Assert.That(secondDocASubscriberCalled, Is.True);
        Assert.That(docBSubscriberCalled, Is.True);
        Assert.That(docA.Value, Is.EqualTo(new SamplePlayerData(0, "DefaultA")));
        Assert.That(docB.Value, Is.EqualTo(new SamplePlayerData(0, "DefaultB")));
    }

    [Test]
    public void BagStore_Snapshot_RemainsFixedAtCaptureTimeAcrossMutations()
    {
        var backend = SaveBackend.InMemory();
        var session = new TestSaveSession(backend);
        var items = session.AddCollection<string, SampleItem>("items", i => i.ItemId);

        items.Upsert(new SampleItem("sword", 1));
        var snapshot = items.Snapshot;

        items.Upsert(new SampleItem("shield", 2));
        items.Remove("sword");

        Assert.That(snapshot.Count, Is.EqualTo(1));
        Assert.That(snapshot.ContainsKey("sword"), Is.True);
        Assert.That(snapshot.ContainsKey("shield"), Is.False);
        Assert.That(items.Count, Is.EqualTo(1));
        Assert.That(items.ContainsKey("shield"), Is.True);
    }

    private sealed class AutoCommitTestSaveSession : SaveSession
    {
        public AutoCommitTestSaveSession(ISaveBackend backend)
            : base(backend) { }

        protected override bool AutoCommitOnDispose => true;

        public new IDoc<T> AddDocument<T>(string key, Func<T> initialValueFactory)
            where T : class => base.AddDocument(key, initialValueFactory);
    }

    private sealed class GatedBackend : ISaveBackend
    {
        private readonly ISaveBackend _inner;

        public GatedBackend(ISaveBackend inner) => _inner = inner;

        public TaskCompletionSource<bool> ReadEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> ReleaseRead { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> WriteEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<bool> ReleaseWrite { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
        {
            ReadEntered.TrySetResult(true);
            await ReleaseRead.Task.WaitAsync(cancellationToken);
            return await _inner.ReadAsync(cancellationToken);
        }

        public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            WriteEntered.TrySetResult(true);
            await ReleaseWrite.Task.WaitAsync(cancellationToken);
            await _inner.WriteAsync(bundle, cancellationToken);
        }
    }

    private sealed class CountingBackend : ISaveBackend
    {
        private readonly ISaveBackend _inner;
        private int _writeCount;

        public CountingBackend(ISaveBackend inner) => _inner = inner;

        public int WriteCount => Volatile.Read(ref _writeCount);

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(cancellationToken);

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _writeCount);
            return _inner.WriteAsync(bundle, cancellationToken);
        }
    }
}

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class ConflictInducingData : IValidatable
{
    public static Action? ValidateHook { get; set; }

    [MemoryPackOrder(0)]
    public int Value { get; set; }

    public void Validate() => ValidateHook?.Invoke();
}

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class HookedValidatableData : IValidatable
{
    public static Action<string>? ValidateHook { get; set; }

    [MemoryPackOrder(0)]
    public string Id { get; set; } = string.Empty;

    [MemoryPackOrder(1)]
    public int Value { get; set; }

    public void Validate() => ValidateHook?.Invoke(Id);
}
