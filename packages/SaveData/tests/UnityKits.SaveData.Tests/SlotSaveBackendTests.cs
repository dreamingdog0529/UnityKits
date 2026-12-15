using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Tests;

public class SlotSaveBackendTests
{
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

    [Test]
    public void Constructor_NullRoot_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new SlotSaveBackend(null!, 0, NullLogger<DirectorySaveBackend>.Instance)
        );
    }

    [Test]
    public void Constructor_WhitespaceOrEmptyRoot_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new SlotSaveBackend(string.Empty, 0, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.Throws<ArgumentException>(() =>
            new SlotSaveBackend("   ", 0, NullLogger<DirectorySaveBackend>.Instance)
        );
    }

    [Test]
    public void Constructor_NegativeSlot_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SlotSaveBackend(_directory, -1, NullLogger<DirectorySaveBackend>.Instance)
        );
    }

    [Test]
    public void Slot_ExposesConfiguredIndex()
    {
        var backend = new SlotSaveBackend(_directory, 7, NullLogger<DirectorySaveBackend>.Instance);
        Assert.That(backend.Slot, Is.EqualTo(7));
    }

    [Test]
    public async Task WriteAsync_UsesSlotSubdirectory()
    {
        var backend = new SlotSaveBackend(_directory, 2, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1, 2, 3 } })
        );

        Assert.That(File.Exists(Path.Combine(_directory, "slot_2", "current.bin")), Is.True);
        Assert.That(
            File.Exists(DirectorySaveBackend.DocumentFilePath(Path.Combine(_directory, "slot_2"), "doc")),
            Is.True
        );
        Assert.That(File.Exists(Path.Combine(_directory, "manifest.bin")), Is.False);
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        var backend = new SlotSaveBackend(_directory, 0, NullLogger<DirectorySaveBackend>.Instance);
        Assert.That(await backend.ReadAsync(), Is.Null);
    }

    [Test]
    public async Task RoundTrip_PreservesPayload()
    {
        var writer = new SlotSaveBackend(_directory, 1, NullLogger<DirectorySaveBackend>.Instance);
        await writer.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["player"] = new byte[] { 10, 20, 30 } })
        );

        var reader = new SlotSaveBackend(_directory, 1, NullLogger<DirectorySaveBackend>.Instance);
        var result = await reader.ReadAsync();
        Assert.That(result!.Documents["player"], Is.EqualTo(new byte[] { 10, 20, 30 }));
    }

    [Test]
    public async Task GenerationBackend_ForwardsSlotInPrepareAndVerifyStamps()
    {
        var backend = new SlotSaveBackend(_directory, 4, NullLogger<DirectorySaveBackend>.Instance);
        SaveStamp? prepareStamp = null;
        SaveStamp? writeVerifyStamp = null;
        SaveStamp? readVerifyStamp = null;

        await backend.WritePreparedAsync(
            seal: true,
            prepare: stamp =>
            {
                prepareStamp = stamp;
                return new SaveBundle(2, new Dictionary<string, byte[]> { ["player"] = new byte[] { 7, 8 } });
            },
            verify: (stamp, bundle) =>
            {
                writeVerifyStamp = stamp;
                return bundle;
            }
        );

        var loaded = await backend.ReadVerifiedAsync(
            (stamp, bundle) =>
            {
                readVerifyStamp = stamp;
                return bundle;
            }
        );

        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Documents["player"], Is.EqualTo(new byte[] { 7, 8 }));
        Assert.That(prepareStamp, Is.EqualTo(new SaveStamp(4, 1, false, true)));
        Assert.That(writeVerifyStamp, Is.EqualTo(new SaveStamp(4, 1, false, true)));
        Assert.That(readVerifyStamp, Is.EqualTo(new SaveStamp(4, 1, false, true)));
    }
}
