using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Tests;

public class FluentAndExtensionsTests
{
    private static readonly byte[] _key = Enumerable.Range(0, 32).Select(i => (byte)(i + 1)).ToArray();
    private static readonly string[] _allKeys = new[] { "profile", "inventory" };
    private static readonly string[] _profileKeyOnly = new[] { "profile" };
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "SaveDataFluentTests_" + Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task SaveBackend_FluentPipeline_RoundTripsCompressedEncryptedSlot()
    {
        using var writerBackend = SaveBackend
            .Directory(_directory)
            .WithSlot(2)
            .WithCompression(CompressionLevel.Fastest)
            .WithEncryption(_key);

        var writer = new FluentSession(writerBackend);
        writer.Profile.Update(p => p with { Name = "FluentHero", Level = 77 });
        writer.Inventory.Upsert(new SampleItem("potion", 5));
        await writer.CommitAsync();

        using var readerBackend = SaveBackend.Directory(_directory).WithSlot(2).WithCompression().WithEncryption(_key);

        var reader = new FluentSession(readerBackend);
        var loadResult = await reader.LoadAsync();

        Assert.That(loadResult.Found, Is.True);
        Assert.That(reader.LastLoadedFormatVersion, Is.EqualTo(SaveSession.CurrentFormatVersion));
        Assert.That(reader.Profile.Value.Name, Is.EqualTo("FluentHero"));
        Assert.That(reader.Profile.Value.Level, Is.EqualTo(77));
        Assert.That(reader.Inventory["potion"].Count, Is.EqualTo(5));
    }

    [Test]
    public async Task SaveBackend_FluentPipeline_RoundTripsEncryptedThenCompressedSlot()
    {
        using var writerBackend = SaveBackend
            .Directory(_directory)
            .WithSlot(2)
            .WithEncryption(_key)
            .WithCompression(CompressionLevel.Fastest);

        var writer = new FluentSession(writerBackend);
        writer.Profile.Update(p => p with { Name = "ReverseOrderHero", Level = 42 });
        writer.Inventory.Upsert(new SampleItem("elixir", 3));
        await writer.CommitAsync();

        using var readerBackend = SaveBackend
            .Directory(_directory)
            .WithSlot(2)
            .WithEncryption(_key)
            .WithCompression(CompressionLevel.Fastest);

        var reader = new FluentSession(readerBackend);
        var loadResult = await reader.LoadAsync();

        Assert.That(loadResult.Found, Is.True);
        Assert.That(reader.Profile.Value.Name, Is.EqualTo("ReverseOrderHero"));
        Assert.That(reader.Profile.Value.Level, Is.EqualTo(42));
        Assert.That(reader.Inventory["elixir"].Count, Is.EqualTo(3));
    }

    [Test]
    public async Task SaveBackend_FluentPipeline_InMemoryBothOrders_RoundTrip()
    {
        var memoryA = SaveBackend.InMemory();
        using (var backendA = memoryA.WithCompression().WithEncryption(_key))
        {
            var sessionA = new FluentSession(backendA);
            sessionA.Profile.Update(p => p with { Name = "OrderA", Level = 11 });
            await sessionA.CommitAsync();

            var readerA = new FluentSession(backendA);
            var resultA = await readerA.LoadAsync();
            Assert.That(resultA.Found, Is.True);
            Assert.That(readerA.Profile.Value.Name, Is.EqualTo("OrderA"));
            Assert.That(readerA.Profile.Value.Level, Is.EqualTo(11));
        }

        var memoryB = SaveBackend.InMemory();
        using (var backendB = memoryB.WithEncryption(_key).WithCompression())
        {
            var sessionB = new FluentSession(backendB);
            sessionB.Profile.Update(p => p with { Name = "OrderB", Level = 22 });
            await sessionB.CommitAsync();

            var readerB = new FluentSession(backendB);
            var resultB = await readerB.LoadAsync();
            Assert.That(resultB.Found, Is.True);
            Assert.That(readerB.Profile.Value.Name, Is.EqualTo("OrderB"));
            Assert.That(readerB.Profile.Value.Level, Is.EqualTo(22));
        }
    }

    [Test]
    public async Task SaveBackend_FluentPipeline_CrossSlotCopy_ThrowsSaveTamperDetectedException()
    {
        using (var writerBackend = SaveBackend.Directory(_directory).WithSlot(2).WithCompression().WithEncryption(_key))
        {
            var writer = new FluentSession(writerBackend);
            writer.Profile.Update(p => p with { Name = "SlotBound", Level = 99 });
            await writer.CommitAsync();
        }

        CopyDirectory(Path.Combine(_directory, "slot_2"), Path.Combine(_directory, "slot_3"));

        using var wrongSlot = SaveBackend.Directory(_directory).WithSlot(3).WithCompression().WithEncryption(_key);
        var reader = new FluentSession(wrongSlot);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.LoadAsync());
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        foreach (var subDir in Directory.GetDirectories(sourceDir))
            CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
    }

    [Test]
    public async Task InMemorySaveBackend_IsolatesSnapshotsAndSupportsClear()
    {
        var backend = SaveBackend.InMemory();
        Assert.That(backend.HasData, Is.False);
        Assert.That(backend.TryGetBundle(out _), Is.False);

        var session = new FluentSession(backend);
        session.Profile.Update(p => p with { Name = "Alice", Level = 10 });
        await session.CommitAsync();

        Assert.That(backend.HasData, Is.True);
        Assert.That(backend.TryGetBundle(out var bundle), Is.True);
        Assert.That(bundle, Is.Not.Null);

        bundle!.Documents["profile"][0] ^= 0xFF;

        var reader = new FluentSession(backend);
        await reader.LoadAsync();
        Assert.That(reader.Profile.Value.Name, Is.EqualTo("Alice"));

        backend.Clear();
        Assert.That(backend.HasData, Is.False);
        Assert.That((await reader.LoadAsync()).Found, Is.False);
        Assert.That(reader.LastLoadedFormatVersion, Is.EqualTo(0));
    }

    [Test]
    public async Task SaveSession_DocumentKeysAndDirtyDocumentKeys_TrackState()
    {
        var backend = SaveBackend.InMemory();
        var session = new FluentSession(backend);

        Assert.That(session.DocumentKeys, Is.EqualTo(_allKeys));
        Assert.That(session.GetDirtyDocumentKeys(), Is.Empty);

        session.Profile.Update(p => p with { Level = 2 });
        Assert.That(session.GetDirtyDocumentKeys(), Is.EqualTo(_profileKeyOnly));

        session.Inventory.Upsert(new SampleItem("sword", 1));
        Assert.That(session.GetDirtyDocumentKeys(), Is.EqualTo(_allKeys));

        await session.CommitAsync();
        Assert.That(session.GetDirtyDocumentKeys(), Is.Empty);
    }

    [Test]
    public async Task SaveSession_AddValidator_SupportsFluentChaining()
    {
        var session = new FluentSession(SaveBackend.InMemory());
        var called = 0;

        var chained = session.AddValidator(_ => called++).AddValidator(new CountingValidator(() => called++));

        Assert.That(chained, Is.SameAs(session));
        session.Profile.Update(p => p with { Level = 5 });
        await session.CommitAsync();

        Assert.That(called, Is.EqualTo(2));
    }

    [Test]
    public async Task SaveSession_ResetToDefaults_ResetsAllDocumentsAndMarksDirty()
    {
        var backend = SaveBackend.InMemory();
        var session = new FluentSession(backend);
        session.Profile.Update(p => p with { Name = "Custom", Level = 99 });
        session.Inventory.Upsert(new SampleItem("shield", 3));
        await session.CommitAsync();
        Assert.That(session.IsDirty, Is.False);

        var profileNotifications = 0;
        var bagNotifications = 0;
        session.Profile.Changed += _ => profileNotifications++;
        session.Inventory.Changed += _ => bagNotifications++;

        session.ResetToDefaults();

        Assert.That(session.Profile.Value.Name, Is.EqualTo("Hero"));
        Assert.That(session.Profile.Value.Level, Is.EqualTo(1));
        Assert.That(session.Inventory.Count, Is.EqualTo(0));
        Assert.That(session.IsDirty, Is.True);
        Assert.That(profileNotifications, Is.EqualTo(1));
        Assert.That(bagNotifications, Is.EqualTo(1));
    }

    [Test]
    public async Task SaveMigration_Create_RunsDelegateMigrationOnLoad()
    {
        var backend = SaveBackend.InMemory();
        await backend.WriteAsync(new SaveBundle(0, new Dictionary<string, byte[]>()));

        var migrated = false;
        var migration = SaveMigration.Create(0, SaveSession.CurrentFormatVersion, bundle =>
        {
            migrated = true;
            return new SaveBundle(SaveSession.CurrentFormatVersion, bundle.Documents);
        });

        var session = new FluentSession(backend, new[] { migration });
        var result = await session.LoadAsync();

        Assert.That(migrated, Is.True);
        Assert.That(result.Found, Is.True);
        Assert.That(result.FormatVersion, Is.EqualTo(SaveSession.CurrentFormatVersion));
    }

    private sealed class FluentSession : SaveSession
    {
        public FluentSession(ISaveBackend backend, IEnumerable<ISaveMigration>? migrations = null)
            : base(backend, migrations)
        {
            Profile = AddDocument("profile", static () => new SamplePlayerData(1, "Hero"));
            Inventory = AddCollection<string, SampleItem>("inventory", static i => i.ItemId);
        }

        public IDoc<SamplePlayerData> Profile { get; }

        public IBag<string, SampleItem> Inventory { get; }
    }

    private sealed class CountingValidator : ISaveValidator
    {
        private readonly Action _onValidate;

        public CountingValidator(Action onValidate) => _onValidate = onValidate;

        public void Validate(ISaveSession session) => _onValidate();
    }
}
