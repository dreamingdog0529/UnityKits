using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using PlayerData.Persistence;

namespace PlayerData.Core.Tests;

public class DirectorySaveBackendTests
{
    private static readonly string[] _expected = new[] { "keep" };
    private string _directory = null!;

    [SetUp]
    public void SetUp()
    {
        _directory = Path.Combine(Path.GetTempPath(), "PlayerData.Core.Tests_" + Guid.NewGuid().ToString("N"));
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        var backend = new DirectorySaveBackend(_directory);
        var result = await backend.ReadAsync();
        Assert.That(result, Is.Null);
    }

    [Test]
    public void Constructor_NullRoot_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DirectorySaveBackend(null!));
    }

    [Test]
    public async Task WriteAsync_NullBundle_Throws()
    {
        var backend = new DirectorySaveBackend(_directory);
        Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.WriteAsync(null!));
    }

    [Test]
    public async Task WriteAsync_ThenReadAsync_RoundTripsMultipleDocuments()
    {
        var backend = new DirectorySaveBackend(_directory);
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
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["keep"] = new byte[] { 1 }, ["drop"] = new byte[] { 2 } }));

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
        // パスの区切り文字を含むキーは、docs/ の下にネストしたディレクトリを作ってはいけません。
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["player/profile"] = new byte[] { 1, 2, 3 }, ["nested\\key"] = new byte[] { 4 } }));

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
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["player"] = new byte[] { 1 }, ["items"] = new byte[] { 2 } }));

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "items"));

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_CorruptManifest_Throws()
    {
        Directory.CreateDirectory(_directory);
        // フォーマットのバージョンの int32 のあとで切り詰められています。ParseManifest がきれいに失敗するはずです。
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), new byte[] { 1, 0, 0, 0 });

        var backend = new DirectorySaveBackend(_directory);
        Assert.ThrowsAsync<EndOfStreamException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task WriteAsync_OverwriteExisting_ReplacesContents()
    {
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 1, 1, 1 } }));
        await backend.WriteAsync(new SaveBundle(3, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 9, 9 } }));

        var result = await backend.ReadAsync();
        Assert.That(result!.FormatVersion, Is.EqualTo(3));
        Assert.That(result.Documents["doc"], Is.EqualTo(new byte[] { 9, 9 }));
    }

    [Test]
    public async Task WriteAsync_EmptyDocumentPayload_RoundTrips()
    {
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["empty"] = Array.Empty<byte>() }));

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["empty"], Is.EqualTo(Array.Empty<byte>()));
    }

    [Test]
    public async Task WriteAsync_KeysThatSanitizeToTheSameName_RoundTripIndependently()
    {
        // I1: "a/b" と "a_b"、"Foo.Bar" と "Foo_Bar" は、置換方式では同じファイル名に潰れていました。
        var backend = new DirectorySaveBackend(_directory);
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
        // C1: 最新の世代が壊れても、直前の世代のセーブが読めなければなりません。
        var backend = new DirectorySaveBackend(_directory);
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
        // C1: ポインタの切り替え途中で落ちて一時ファイルが残っても、直前のセーブが読めなければなりません。
        var backend = new DirectorySaveBackend(_directory);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = new byte[] { 7 } }));

        await File.WriteAllBytesAsync(Path.Combine(_directory, "current.deadbeef.tmp"), new byte[] { 0xFF, 0xFF });

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 7 }));
    }

    [Test]
    public async Task ReadAsync_ManifestDeclaresHugeKeyCount_ThrowsInvalidData()
    {
        // I5: 壊れたマニフェストの巨大な count で、巨大な配列を確保してはいけません。
        Directory.CreateDirectory(_directory);
        var manifest = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), int.MaxValue);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);

        var backend = new DirectorySaveBackend(_directory);
        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_LegacyFlatLayout_IsStillReadable()
    {
        // 世代方式へ移る前に書かれたセーブ（{root}/manifest.bin + {root}/docs/）も読めなければなりません。
        Directory.CreateDirectory(Path.Combine(_directory, "docs"));
        var key = System.Text.Encoding.UTF8.GetBytes("doc");
        var manifest = new byte[8 + 4 + key.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(8, 4), key.Length);
        key.CopyTo(manifest.AsSpan(12));
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "docs", "doc.bin"), new byte[] { 5, 6 });

        var backend = new DirectorySaveBackend(_directory);
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(new byte[] { 5, 6 }));
    }

    [Test]
    public async Task WriteAsync_ConcurrentInstancesSameRoot_ProduceOneCompleteBundle()
    {
        // I2: 同じルートへの同時書き込みで、2つのバンドルが混ざった状態になってはいけません。
        var documentsA = new Dictionary<string, byte[]>();
        var documentsB = new Dictionary<string, byte[]>();
        for (var i = 0; i < 8; i++)
        {
            documentsA["doc" + i] = new byte[] { 1, (byte)i };
            documentsB["doc" + i] = new byte[] { 2, (byte)i };
        }

        var backendA = new DirectorySaveBackend(_directory);
        var backendB = new DirectorySaveBackend(_directory);
        var writeA = backendA.WriteAsync(new SaveBundle(1, documentsA)).AsTask();
        var writeB = backendB.WriteAsync(new SaveBundle(1, documentsB)).AsTask();
        await Task.WhenAll(writeA, writeB);

        var result = await new DirectorySaveBackend(_directory).ReadAsync();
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

    private sealed class CaptureLogger : ILogger<DirectorySaveBackend>
    {
        public readonly List<(LogLevel Level, string Message, Exception? Exception)> Entries = new();

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception), exception));

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose() { }
        }
    }
}
