using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Tests;

public class DirectorySaveBackendTests
{
    private static readonly string[] _expected = new[] { "keep" };
    private static readonly string[] _docKeys = new[] { "doc" };
    private static readonly string[] _emptyKeys = new[] { string.Empty };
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
    public async Task WriteAsync_KeepsOnlyCurrentAndPreviousGenerations()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]> { ["a"] = new byte[] { 1 } };

        await backend.WriteAsync(new SaveBundle(2, documents));
        await backend.WriteAsync(new SaveBundle(2, documents));
        await backend.WriteAsync(new SaveBundle(2, documents));

        var generations = Directory.GetDirectories(Path.Combine(_directory, "generations"));
        Assert.That(generations, Has.Length.EqualTo(2));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-2")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-1")), Is.False);
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var result = await backend.ReadAsync();
        Assert.That(result, Is.Null);
    }

    [Test]
    public void Constructor_NullRoot_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new DirectorySaveBackend(null!, NullLogger<DirectorySaveBackend>.Instance)
        );
    }

    [Test]
    public async Task WriteAsync_NullBundle_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.WriteAsync(null!));
    }

    [Test]
    public async Task WriteAsync_ThenReadAsync_RoundTripsMultipleDocuments()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]> { ["a"] = new byte[] { 1, 2 }, ["b"] = new byte[] { 3, 4, 5 } };
        await backend.WriteAsync(new SaveBundle(2, documents));

        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.FormatVersion, Is.EqualTo(2));
        Assert.That(result.Documents["a"], Is.EqualTo(new byte[] { 1, 2 }));
        Assert.That(result.Documents["b"], Is.EqualTo(new byte[] { 3, 4, 5 }));
    }

    [Test]
    public async Task WriteAsync_RemovesOrphanedDocumentFiles()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]> { ["keep"] = new byte[] { 1 }, ["drop"] = new byte[] { 2 } }
            )
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["keep"] = new byte[] { 9 } }));

        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(_directory, "keep")), Is.True);
        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(_directory, "drop")), Is.False);

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents.Keys, Is.EquivalentTo(_expected));
        Assert.That(result.Documents["keep"], Is.EqualTo(new byte[] { 9 }));
    }

    [Test]
    public async Task WriteAsync_EscapesPathSeparatorsInKeys()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]>
                {
                    ["player/profile"] = new byte[] { 1, 2, 3 },
                    ["nested\\key"] = new byte[] { 4 },
                }
            )
        );

        var docsDir = Path.GetDirectoryName(DirectorySaveBackend.DocumentFilePath(_directory, "player/profile"))!;
        Assert.That(Directory.GetDirectories(docsDir), Is.Empty);
        var files = Directory.GetFiles(docsDir, "*.bin");
        Assert.That(files, Has.Length.EqualTo(2));
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            Assert.That(name, Does.Not.Contain("/"));
            Assert.That(name, Does.Not.Contain("\\"));
        }

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["player/profile"], Is.EqualTo(new byte[] { 1, 2, 3 }));
        Assert.That(result.Documents["nested\\key"], Is.EqualTo(new byte[] { 4 }));
    }

    [Test]
    public async Task ReadAsync_ManifestListsMissingDocumentFile_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]> { ["player"] = new byte[] { 1 }, ["items"] = new byte[] { 2 } }
            )
        );

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "items"));

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_CorruptManifest_Throws()
    {
        Directory.CreateDirectory(_directory);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), new byte[] { 1, 0, 0, 0 });

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<EndOfStreamException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task WriteAsync_OverwriteExisting_ReplacesContents()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1, 1, 1 } })
        );
        await backend.WriteAsync(new SaveBundle(3, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 9, 9 } }));

        var result = await backend.ReadAsync();
        Assert.That(result!.FormatVersion, Is.EqualTo(3));
        Assert.That(result.Documents["doc"], Is.EqualTo(new byte[] { 9, 9 }));
    }

    [Test]
    public async Task WriteAsync_EmptyDocumentPayload_RoundTrips()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["empty"] = Array.Empty<byte>() }));

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["empty"], Is.EqualTo(Array.Empty<byte>()));
    }

    [Test]
    public async Task WriteAsync_KeysThatSanitizeToTheSameName_RoundTripIndependently()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]>
                {
                    ["a/b"] = new byte[] { 1 },
                    ["a_b"] = new byte[] { 2 },
                    ["Foo.Bar"] = new byte[] { 3 },
                    ["Foo_Bar"] = new byte[] { 4 },
                }
            )
        );

        var result = await backend.ReadAsync();

        Assert.That(result!.Documents.Count, Is.EqualTo(4));
        Assert.That(result.Documents["a/b"], Is.EqualTo(new byte[] { 1 }));
        Assert.That(result.Documents["a_b"], Is.EqualTo(new byte[] { 2 }));
        Assert.That(result.Documents["Foo.Bar"], Is.EqualTo(new byte[] { 3 }));
        Assert.That(result.Documents["Foo_Bar"], Is.EqualTo(new byte[] { 4 }));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationDamaged_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1 } }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 2 } }));

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public async Task ReadAsync_LeftoverPointerTempFile_IsIgnored()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 7 } }));

        await File.WriteAllBytesAsync(Path.Combine(_directory, "current.deadbeef.tmp"), new byte[] { 0xFF, 0xFF });

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 7 }));
    }

    [Test]
    public async Task ReadAsync_ManifestDeclaresHugeKeyCount_ThrowsInvalidData()
    {
        Directory.CreateDirectory(_directory);
        var manifest = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), int.MaxValue);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_LegacyFlatLayout_IsStillReadable()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "docs"));
        var key = System.Text.Encoding.UTF8.GetBytes("doc");
        var manifest = new byte[8 + 4 + key.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(8, 4), key.Length);
        key.CopyTo(manifest.AsSpan(12));
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "docs", "doc.bin"), new byte[] { 5, 6 });

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 5, 6 }));
    }

    [Test]
    public async Task WriteAsync_ConcurrentInstancesSameRoot_ProduceOneCompleteBundle()
    {
        var documentsA = new Dictionary<string, byte[]>();
        var documentsB = new Dictionary<string, byte[]>();
        for (var i = 0; i < 8; i++)
        {
            documentsA["doc" + i] = new byte[] { 1, (byte)i };
            documentsB["doc" + i] = new byte[] { 2, (byte)i };
        }

        var backendA = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var backendB = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var writeA = backendA.WriteAsync(new SaveBundle(1, documentsA)).AsTask();
        var writeB = backendB.WriteAsync(new SaveBundle(1, documentsB)).AsTask();
        await Task.WhenAll(writeA, writeB);

        var result = await new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance).ReadAsync();
        Assert.That(result, Is.Not.Null);
        var first = result!.Documents["doc0"][0];
        Assert.That(first, Is.AnyOf((byte)1, (byte)2));
        foreach (var pair in result.Documents)
            Assert.That(pair.Value[0], Is.EqualTo(first), "バンドルが混ざっています");
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationDamaged_LogsWarningAndFallsBack()
    {
        var logger = new CaptureLogger();
        var backend = new DirectorySaveBackend(_directory, logger);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1 } }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 2 } }));

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        var result = await backend.ReadAsync();

        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 1 }));
        Assert.That(logger.Entries.Count, Is.EqualTo(1));
        Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
        Assert.That(logger.Entries[0].Exception, Is.Not.Null);
    }

    [Test]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Interoperability",
        "CA1416",
        Justification = "The test returns early on Windows and only reaches File.SetUnixFileMode on Unix platforms."
    )]
    public async Task WriteAsync_CleanupFailure_DoesNotFailWrite()
    {
        if (OperatingSystem.IsWindows())
            Assert.Ignore("This test drives cleanup failure through Unix directory permissions.");

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1 } }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 2 } }));

        var firstGeneration = Path.Combine(_directory, "generations", "gen-1");
        Assert.That(Directory.Exists(firstGeneration), Is.True);
        var lockedDirectories = new List<string>();
        try
        {
            foreach (var directory in Directory.GetDirectories(firstGeneration, "*", SearchOption.AllDirectories))
                lockedDirectories.Add(directory);
            lockedDirectories.Add(firstGeneration);
            foreach (var directory in lockedDirectories)
                File.SetUnixFileMode(
                    directory,
                    UnixFileMode.UserRead
                        | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead
                        | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead
                        | UnixFileMode.OtherExecute
                );

            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 3 } }));

            var result = await backend.ReadAsync();
            Assert.That(
                result!.Documents["doc"],
                Is.EqualTo(new byte[] { 3 }),
                "cleanup of the old generation fails, but the write itself must succeed"
            );
        }
        finally
        {
            foreach (var directory in lockedDirectories)
                File.SetUnixFileMode(
                    directory,
                    UnixFileMode.UserRead
                        | UnixFileMode.UserWrite
                        | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead
                        | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead
                        | UnixFileMode.OtherExecute
                );
        }
    }

    [Test]
    public async Task WriteAsync_KeyWithSurrogatePair_RoundTripsAndEscapesUniquely()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]>
        {
            ["🎮"] = new byte[] { 1 },
            ["🎯"] = new byte[] { 2 },
            ["🎮a"] = new byte[] { 3 },
            ["🎮b"] = new byte[] { 4 },
        };
        await backend.WriteAsync(new SaveBundle(1, documents));

        var paths = new HashSet<string>();
        foreach (var key in documents.Keys)
            paths.Add(DirectorySaveBackend.DocumentFilePath(_directory, key));
        Assert.That(
            paths,
            Has.Count.EqualTo(documents.Count),
            "keys containing surrogate pairs must escape to a unique file name per key"
        );

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents.Count, Is.EqualTo(documents.Count));
        foreach (var pair in documents)
            Assert.That(result.Documents[pair.Key], Is.EqualTo(pair.Value));
    }

    [Test]
    public async Task ReadAsync_ManifestWithOutOfRangeKeyLength_ThrowsInvalidDataException()
    {
        Directory.CreateDirectory(_directory);
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var manifestPath = Path.Combine(_directory, "manifest.bin");

        var hugeLength = new byte[12];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(4, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(8, 4), int.MaxValue);
        await File.WriteAllBytesAsync(manifestPath, hugeLength);
        Assert.CatchAsync<IOException>(
            async () => await backend.ReadAsync(),
            "a key length beyond the remaining bytes must fail instead of reading past the buffer"
        );

        var negativeLength = new byte[12];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(4, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(8, 4), -1);
        await File.WriteAllBytesAsync(manifestPath, negativeLength);
        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_OversizedManifestFile_ThrowsWithoutReadingWholeFile()
    {
        Directory.CreateDirectory(_directory);
        using (var stream = new FileStream(Path.Combine(_directory, "manifest.bin"), FileMode.Create, FileAccess.Write))
            stream.SetLength(16L * 1024 * 1024 + 1);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<InvalidDataException>(
            async () => await backend.ReadAsync(),
            "a manifest past the size cap must be rejected from its length alone"
        );
    }

    [Test]
    public async Task WriteAsync_DoesNotRetainBundle_CallerReuseDoesNotCorruptSave()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var payload = new byte[] { 1, 2, 3 };
        var documents = new Dictionary<string, byte[]> { ["doc"] = payload, ["other"] = new byte[] { 9 } };
        await backend.WriteAsync(new SaveBundle(1, documents));

        payload[0] = 99;
        documents["doc"] = new byte[] { 7, 7 };
        documents["extra"] = new byte[] { 5 };
        documents.Remove("other");

        var result = await backend.ReadAsync();
        Assert.That(
            result!.Documents.Count,
            Is.EqualTo(2),
            "later edits to the caller's dictionary must not leak into the save"
        );
        Assert.That(
            result.Documents["doc"],
            Is.EqualTo(new byte[] { 1, 2, 3 }),
            "later edits to the caller's array must not leak into the save"
        );
        Assert.That(result.Documents["other"], Is.EqualTo(new byte[] { 9 }));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationManifestNegativeFormatVersion_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1 } }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 2 } }));

        var manifestPath = Path.Combine(_directory, "generations", "gen-2", "manifest.bin");
        await File.WriteAllBytesAsync(manifestPath, DirectorySaveBackend.BuildManifest(-1, _docKeys));

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 1 }));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationManifestEmptyKey_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1 } }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 2 } }));

        var manifestPath = Path.Combine(_directory, "generations", "gen-2", "manifest.bin");
        await File.WriteAllBytesAsync(manifestPath, DirectorySaveBackend.BuildManifest(1, _emptyKeys));

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 1 }));
    }

    private sealed class CaptureLogger : ILogger<DirectorySaveBackend>
    {
        public readonly List<(LogLevel Level, string Message, Exception? Exception)> Entries = new();

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Entries.Add((logLevel, formatter(state, exception), exception));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose() { }
        }
    }
}
