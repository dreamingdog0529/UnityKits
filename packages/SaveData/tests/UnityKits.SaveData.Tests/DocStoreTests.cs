using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Tests;

public class DocStoreTests
{
    [Test]
    public void Update_ReturnsAndAppliesUpdatedValue()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));

        var result = store.Update(current => current with { Level = current.Level + 1 });

        Assert.That(result.Level, Is.EqualTo(2));
        Assert.That(store.Value.Level, Is.EqualTo(2));
    }

    [Test]
    public void Replace_SetsValue()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        store.Replace(new SamplePlayerData(9, "X"));
        Assert.That(store.Value, Is.EqualTo(new SamplePlayerData(9, "X")));
    }

    [Test]
    public void Update_ConcurrentIncrements_NoLostUpdates()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        const int threadCount = 8;
        const int incrementsPerThread = 500;

        Parallel.For(0, threadCount, _ =>
        {
            for (var i = 0; i < incrementsPerThread; i++)
                store.Update(current => current with { Level = current.Level + 1 });
        });

        Assert.That(store.Value.Level, Is.EqualTo(1 + threadCount * incrementsPerThread));
    }

    [Test]
    public void Changed_FiresWithPreviousAndCurrent()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        DocChange<SamplePlayerData>? observed = null;
        store.Changed += value => observed = value;

        store.Update(current => current with { Level = 99 });

        Assert.That(observed, Is.Not.Null);
        Assert.That(observed!.Value.Previous!.Level, Is.EqualTo(1));
        Assert.That(observed.Value.Current.Level, Is.EqualTo(99));
    }

    [Test]
    public void Update_NullUpdater_Throws()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        Assert.Throws<ArgumentNullException>(() => store.Update(null!));
    }

    [Test]
    public void Update_WithState_AppliesUpdaterAndThreadsState()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));

        var result = store.Update(5, static (amount, current) => current with { Level = current.Level + amount });

        Assert.That(result.Level, Is.EqualTo(6));
        Assert.That(store.Value.Level, Is.EqualTo(6));
    }

    [Test]
    public void Update_WithState_NullUpdater_Throws()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        Assert.Throws<ArgumentNullException>(() => store.Update<int>(5, null!));
    }

    [Test]
    public void Constructor_NullFactory_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DocStore<SamplePlayerData>(null!));
    }

    [Test]
    public void Constructor_FactoryReturningNull_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new DocStore<SamplePlayerData>(() => null!));
    }

    [Test]
    public void Update_UpdaterReturningNull_Throws()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        Assert.Throws<InvalidOperationException>(() => store.Update(_ => null!));
    }

    [Test]
    public void Replace_NullValue_Throws()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        Assert.Throws<ArgumentNullException>(() => store.Replace(null!));
    }

    [Test]
    public void Replace_FiresChangedWithPreviousAndCurrent()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        DocChange<SamplePlayerData>? observed = null;
        store.Changed += value => observed = value;

        store.Replace(new SamplePlayerData(3, "Replaced"));

        Assert.That(observed, Is.Not.Null);
        Assert.That(observed!.Value.Previous, Is.EqualTo(new SamplePlayerData(1, "New")));
        Assert.That(observed.Value.Current, Is.EqualTo(new SamplePlayerData(3, "Replaced")));
    }

    [Test]
    public async Task MutatingValueInPlace_DoesNotMarkDirty()
    {
        var directory = Path.Combine(Path.GetTempPath(), "UnityKits.SaveData.Tests_" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new TestSaveSession(
                new DirectorySaveBackend(directory, NullLogger<DirectorySaveBackend>.Instance)
            );
            var doc = session.AddDocument("mutable", () => new MutablePlayerData { Level = 1, Name = "New" });
            doc.Update(current => new MutablePlayerData { Level = 2, Name = current.Name });
            await session.CommitAsync();
            Assert.That(session.IsDirty, Is.False);

            var changes = 0;
            doc.Changed += _ => changes++;
            doc.Value.Level = 99;

            Assert.That(doc.Value.Level, Is.EqualTo(99), "the in-place mutation itself is visible through Value");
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
    public void Update_UpdaterMayRunMultipleTimesUnderContention()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        var updaterCalls = 0;
        var interfered = false;

        var result = store.Update(current =>
        {
            Interlocked.Increment(ref updaterCalls);
            if (!interfered)
            {
                interfered = true;
                store.Replace(new SamplePlayerData(10, "Interfering"));
            }
            return current with { Level = current.Level + 1 };
        });

        Assert.That(updaterCalls, Is.EqualTo(2), "a lost CAS race must re-run the updater against the newer value");
        Assert.That(result.Level, Is.EqualTo(11));
        Assert.That(store.Value.Level, Is.EqualTo(11));
    }

    [Test]
    public void Update_MultipleSubscribers_AllReceiveChange()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        var a = 0;
        var b = 0;
        store.Changed += _ => a++;
        store.Changed += _ => b++;

        store.Update(p => p with { Level = 2 });

        Assert.That(a, Is.EqualTo(1));
        Assert.That(b, Is.EqualTo(1));
    }

    [Test]
    public void CaptureForEdit_AndTryReplaceForEdit_AppliesOnMatchingVersionAndDefersNotification()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        DocChange<SamplePlayerData>? observed = null;
        store.Changed += change => observed = change;

        var snapshot = store.CaptureForEdit();
        Assert.That(snapshot.Value, Is.EqualTo(new SamplePlayerData(1, "New")));

        var applied = store.TryReplaceForEdit(snapshot.Version, new SamplePlayerData(5, "Edited"), out var notify);
        Assert.That(applied, Is.True);
        Assert.That(store.Value, Is.EqualTo(new SamplePlayerData(5, "Edited")));
        Assert.That(observed, Is.Null, "notification must be returned to execute outside the mutation lock");
        Assert.That((object?)notify, Is.Not.Null);

        notify!();
        Assert.That(observed, Is.Not.Null);
        Assert.That(observed!.Value.Previous, Is.EqualTo(new SamplePlayerData(1, "New")));
        Assert.That(observed.Value.Current, Is.EqualTo(new SamplePlayerData(5, "Edited")));
    }

    [Test]
    public void TryReplaceForEdit_StaleVersion_ReturnsFalseWithoutMutating()
    {
        var store = new DocStore<SamplePlayerData>(() => new SamplePlayerData(1, "New"));
        var snapshot = store.CaptureForEdit();
        store.Replace(new SamplePlayerData(2, "Newer"));

        var applied = store.TryReplaceForEdit(snapshot.Version, new SamplePlayerData(9, "Stale"), out var notify);
        Assert.That(applied, Is.False);
        Assert.That((object?)notify, Is.Null);
        Assert.That(store.Value, Is.EqualTo(new SamplePlayerData(2, "Newer")));
    }
}

[MemoryPackable(GenerateType.VersionTolerant)]
public partial class MutablePlayerData
{
    [MemoryPackOrder(0)]
    public int Level { get; set; }

    [MemoryPackOrder(1)]
    public string Name { get; set; } = string.Empty;
}
