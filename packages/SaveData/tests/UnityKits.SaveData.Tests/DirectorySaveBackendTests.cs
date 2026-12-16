using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Tests;

public class DirectorySaveBackendTests
{
    private const string WriterRootEnvVar = "UNITYKITS_SAVEDATA_TEST_ROOT";
    private const string WriterIdEnvVar = "UNITYKITS_SAVEDATA_TEST_WRITER_ID";
    private const string WriterIterationsEnvVar = "UNITYKITS_SAVEDATA_TEST_ITERATIONS";

    private static readonly string[] _expected = new[] { "keep" };
    private static readonly string[] _docKeys = new[] { "doc" };
    private static readonly string[] _emptyKeys = new[] { string.Empty };
    private static readonly byte[] _byte1 = new byte[] { 1 };
    private static readonly byte[] _byte2 = new byte[] { 2 };
    private static readonly byte[] _byte3 = new byte[] { 3 };
    private static readonly byte[] _byte4 = new byte[] { 4 };
    private static readonly byte[] _byte7 = new byte[] { 7 };
    private static readonly byte[] _byte9 = new byte[] { 9 };
    private static readonly byte[] _bytes12 = new byte[] { 1, 2 };
    private static readonly byte[] _bytes123 = new byte[] { 1, 2, 3 };
    private static readonly byte[] _bytes345 = new byte[] { 3, 4, 5 };
    private static readonly byte[] _bytes56 = new byte[] { 5, 6 };
    private static readonly byte[] _bytes99 = new byte[] { 9, 9 };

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
        var documents = new Dictionary<string, byte[]> { ["a"] = _byte1 };

        await backend.WriteAsync(new SaveBundle(2, documents));
        await backend.WriteAsync(new SaveBundle(2, documents));
        await backend.WriteAsync(new SaveBundle(2, documents));

        var generations = Directory.GetDirectories(Path.Combine(_directory, "generations"));
        Assert.That(generations, Has.Length.EqualTo(2));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-2")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-1")), Is.False);
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var result = await backend.ReadAsync();
        Assert.That(result, Is.Null);
        Assert.That(Directory.Exists(_directory), Is.False);
    }

    [Test]
    public void Constructor_NullRoot_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new DirectorySaveBackend(null!, NullLogger<DirectorySaveBackend>.Instance)
        );
    }

    [Test]
    public void WriteAsync_NullBundle_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.WriteAsync(null!));
    }

    [Test]
    public async Task WriteAsync_ThenReadAsync_RoundTripsMultipleDocuments()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]> { ["a"] = _bytes12, ["b"] = _bytes345 };
        await backend.WriteAsync(new SaveBundle(2, documents));

        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.FormatVersion, Is.EqualTo(2));
        Assert.That(result.Documents["a"], Is.EqualTo(_bytes12));
        Assert.That(result.Documents["b"], Is.EqualTo(_bytes345));
    }

    [Test]
    public async Task WriteAsync_RemovesOrphanedDocumentFiles()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["keep"] = _byte1, ["drop"] = _byte2 })
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["keep"] = _byte9 }));

        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(_directory, "keep")), Is.True);
        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(_directory, "drop")), Is.False);

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents.Keys, Is.EquivalentTo(_expected));
        Assert.That(result.Documents["keep"], Is.EqualTo(_byte9));
    }

    [Test]
    public async Task WriteAsync_EscapesPathSeparatorsInKeys()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]> { ["player/profile"] = _bytes123, ["nested\\key"] = _byte4 }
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
        Assert.That(result!.Documents["player/profile"], Is.EqualTo(_bytes123));
        Assert.That(result.Documents["nested\\key"], Is.EqualTo(_byte4));
    }

    [Test]
    public async Task WriteAsync_CaseSensitiveSeparatorsAndEmojiKeys_UseFixedLengthHashedFiles()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["Profile"] = _byte1,
            ["profile"] = _byte2,
            ["dir/sub\\key"] = _byte3,
            ["🎮🎯"] = _byte4,
        };

        await backend.WriteAsync(new SaveBundle(1, documents));

        var docsDir = Path.Combine(_directory, "generations", "v2-1", "docs");
        var files = Directory.GetFiles(docsDir);
        Assert.That(files, Has.Length.EqualTo(documents.Count));
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            Assert.That(name.StartsWith("d-", StringComparison.Ordinal), Is.True);
            Assert.That(name.EndsWith(".bin", StringComparison.Ordinal), Is.True);
            Assert.That(name.Length, Is.EqualTo(70));
            for (var i = 2; i < 66; i++)
            {
                var c = name[i];
                Assert.That(c is >= '0' and <= '9' or >= 'a' and <= 'f', Is.True);
            }
        }

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents.Count, Is.EqualTo(4));
        Assert.That(result.Documents["Profile"], Is.EqualTo(_byte1));
        Assert.That(result.Documents["profile"], Is.EqualTo(_byte2));
        Assert.That(result.Documents["dir/sub\\key"], Is.EqualTo(_byte3));
        Assert.That(result.Documents["🎮🎯"], Is.EqualTo(_byte4));
    }

    [Test]
    public void WriteAsync_LoneSurrogateKey_RejectsBeforeCreatingGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]> { ["\uD800"] = _byte1 };

        Assert.ThrowsAsync<EncoderFallbackException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, documents))
        );
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations")), Is.False);
    }

    [Test]
    public void WriteAsync_EmptyKey_RejectsBeforeCreatingGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var documents = new Dictionary<string, byte[]> { [string.Empty] = _byte1 };

        Assert.ThrowsAsync<ArgumentException>(async () => await backend.WriteAsync(new SaveBundle(1, documents)));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations")), Is.False);
    }

    [Test]
    public async Task ReadAsync_InvalidUtf8InManifest_ThrowsInvalidDataException()
    {
        Directory.CreateDirectory(_directory);
        var manifest = new byte[14];
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(8, 4), 2);
        manifest[12] = 0xFF;
        manifest[13] = 0xFE;
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public void CheckLengths_BoundaryValues_AllowExactAndRejectPlusOne()
    {
        const long maxManifest = 16L * 1024 * 1024;
        const long maxDocument = 512L * 1024 * 1024;

        Assert.DoesNotThrow(() => DirectorySaveBackend.CheckLengths(maxManifest, maxDocument));
        Assert.Throws<InvalidDataException>(() => DirectorySaveBackend.CheckLengths(maxManifest + 1, 0));
        Assert.Throws<InvalidDataException>(() => DirectorySaveBackend.CheckLengths(0, maxDocument + 1));
    }

    [Test]
    public async Task ReadAsync_ManifestListsMissingDocumentFile_Throws()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["player"] = _byte1, ["items"] = _byte2 })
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
        await backend.WriteAsync(new SaveBundle(3, new Dictionary<string, byte[]> { ["doc"] = _bytes99 }));

        var result = await backend.ReadAsync();
        Assert.That(result!.FormatVersion, Is.EqualTo(3));
        Assert.That(result.Documents["doc"], Is.EqualTo(_bytes99));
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
                    ["a/b"] = _byte1,
                    ["a_b"] = _byte2,
                    ["Foo.Bar"] = _byte3,
                    ["Foo_Bar"] = _byte4,
                }
            )
        );

        var result = await backend.ReadAsync();

        Assert.That(result!.Documents.Count, Is.EqualTo(4));
        Assert.That(result.Documents["a/b"], Is.EqualTo(_byte1));
        Assert.That(result.Documents["a_b"], Is.EqualTo(_byte2));
        Assert.That(result.Documents["Foo.Bar"], Is.EqualTo(_byte3));
        Assert.That(result.Documents["Foo_Bar"], Is.EqualTo(_byte4));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationDamaged_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(_byte1));
    }

    [Test]
    public async Task ReadAndWrite_FakePointerExceedingExistingV2_IgnoresFakePointer()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        await WritePointerAsync(_directory, 5);

        var read = await backend.ReadAsync();
        Assert.That(read, Is.Not.Null);
        Assert.That(read!.Documents["doc"], Is.EqualTo(_byte2));

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte3 }));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-6")), Is.False);
    }

    [Test]
    public async Task WriteAsync_TwoDamagedThenOneRecoveredThenThreeSavedThenThreeDamaged_PreservesOne()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        var doc2Path = Path.Combine(
            _directory,
            "generations",
            "v2-2",
            "docs",
            DirectorySaveBackend.ToHashedFileName("doc")
        );
        File.Delete(doc2Path);

        var recovered = await backend.ReadAsync();
        Assert.That(recovered, Is.Not.Null);
        Assert.That(recovered!.Documents["doc"], Is.EqualTo(_byte1));

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte3 }));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-1")), Is.True);

        var doc3Path = Path.Combine(
            _directory,
            "generations",
            "v2-3",
            "docs",
            DirectorySaveBackend.ToHashedFileName("doc")
        );
        File.Delete(doc3Path);

        var fallback = await backend.ReadAsync();
        Assert.That(fallback, Is.Not.Null);
        Assert.That(fallback!.Documents["doc"], Is.EqualTo(_byte1));
    }

    [Test]
    public async Task ReadAndWrite_UnpublishedStagingResidue_IsIgnoredAndCleanedUp()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));

        var residue = Path.Combine(_directory, "generations", ".staging-leftover");
        Directory.CreateDirectory(residue);
        await File.WriteAllBytesAsync(Path.Combine(residue, "manifest.bin"), new byte[] { 0xFF, 0xFF });

        var read = await backend.ReadAsync();
        Assert.That(read, Is.Not.Null);
        Assert.That(read!.Documents["doc"], Is.EqualTo(_byte1));

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));
        Assert.That(Directory.Exists(residue), Is.False);
    }

    [Test]
    public void WriteAsync_LongMaxValueGenerationPresent_ThrowsOverflowBeforeModifying()
    {
        var maxDir = Path.Combine(
            _directory,
            "generations",
            "v2-" + long.MaxValue.ToString(CultureInfo.InvariantCulture)
        );
        Directory.CreateDirectory(maxDir);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<OverflowException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }))
        );
        Assert.That(File.Exists(Path.Combine(_directory, "current.bin")), Is.False);
        Assert.That(Directory.GetDirectories(Path.Combine(_directory, "generations")), Has.Length.EqualTo(1));
    }

    [Test]
    public async Task SealedRoot_RejectsPlainWriteAndPropagatesVerifyFailureWithoutFallback()
    {
        await CreateLegacyGenerationAsync(_directory, 1, _byte1);
        await WritePointerAsync(_directory, 1);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WritePreparedAsync(
            seal: true,
            prepare: _ => new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }),
            verify: (_, bundle) => bundle
        );

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte3 }))
        );
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.False);

        Assert.ThrowsAsync<CryptographicException>(async () =>
            await backend.ReadVerifiedAsync((_, _) => throw new CryptographicException("key mismatch"))
        );
    }

    [Test]
    public async Task LegacyGenN_DoesNotAutoPromotePastPointer_AndRetainsLegacyUntilTwoV2Exist()
    {
        await CreateLegacyGenerationAsync(_directory, 1, _byte1);
        await CreateLegacyGenerationAsync(_directory, 2, _byte2);
        await WritePointerAsync(_directory, 1);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var legacyRead = await backend.ReadAsync();
        Assert.That(legacyRead, Is.Not.Null);
        Assert.That(legacyRead!.Documents["doc"], Is.EqualTo(_byte1));

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte3 }));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-1")), Is.True);

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte4 }));
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-4")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "v2-3")), Is.True);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-1")), Is.False);
        Assert.That(Directory.Exists(Path.Combine(_directory, "generations", "gen-2")), Is.False);
    }

    [Test]
    public async Task ReadAsync_LeftoverPointerTempFile_IsIgnored()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte7 }));

        await File.WriteAllBytesAsync(Path.Combine(_directory, "current.deadbeef.tmp"), new byte[] { 0xFF, 0xFF });

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(_byte7));
    }

    [Test]
    public async Task ReadAsync_ManifestDeclaresHugeKeyCount_ThrowsInvalidData()
    {
        Directory.CreateDirectory(_directory);
        var manifest = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), int.MaxValue);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_LegacyFlatLayout_IsStillReadable()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "docs"));
        var key = Encoding.UTF8.GetBytes("doc");
        var manifest = new byte[8 + 4 + key.Length];
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(manifest.AsSpan(8, 4), key.Length);
        key.CopyTo(manifest.AsSpan(12));
        await File.WriteAllBytesAsync(Path.Combine(_directory, "manifest.bin"), manifest);
        await File.WriteAllBytesAsync(Path.Combine(_directory, "docs", "doc.bin"), _bytes56);

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(_bytes56));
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
    public async Task TwoWriters_KeepOnlyCompleteGenerations()
    {
        Directory.CreateDirectory(_directory);
        var assemblyPath = typeof(DirectorySaveBackendTests).Assembly.Location;
        Assert.That(File.Exists(assemblyPath), Is.True, "Test assembly location must exist on disk.");

        using var childA = StartWriterProcess(assemblyPath, _directory, writerId: 1, iterations: 6);
        using var childB = StartWriterProcess(assemblyPath, _directory, writerId: 2, iterations: 6);

        var stdoutA = childA.StandardOutput.ReadToEndAsync();
        var stderrA = childA.StandardError.ReadToEndAsync();
        var stdoutB = childB.StandardOutput.ReadToEndAsync();
        var stderrB = childB.StandardError.ReadToEndAsync();

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await Task.WhenAll(childA.WaitForExitAsync(timeoutCts.Token), childB.WaitForExitAsync(timeoutCts.Token));

        var outA = await stdoutA;
        var errA = await stderrA;
        var outB = await stdoutB;
        var errB = await stderrB;

        Assert.That(childA.ExitCode, Is.EqualTo(0), $"Writer 1 failed:\n{outA}\n{errA}");
        Assert.That(childB.ExitCode, Is.EqualTo(0), $"Writer 2 failed:\n{outB}\n{errB}");

        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents.Count, Is.EqualTo(6));

        var expectedWriter = result.Documents["doc0"][0];
        var expectedIteration = result.Documents["doc0"][1];
        Assert.That(expectedWriter, Is.AnyOf((byte)1, (byte)2));
        for (var i = 0; i < 6; i++)
        {
            var payload = result.Documents["doc" + i.ToString(CultureInfo.InvariantCulture)];
            Assert.That(payload[0], Is.EqualTo(expectedWriter));
            Assert.That(payload[1], Is.EqualTo(expectedIteration));
            Assert.That(payload[2], Is.EqualTo((byte)i));
        }

        var generationDirs = Directory.GetDirectories(Path.Combine(_directory, "generations"));
        Assert.That(generationDirs.Length, Is.LessThanOrEqualTo(2));
        foreach (var dir in generationDirs)
        {
            var name = Path.GetFileName(dir);
            Assert.That(DirectorySaveBackend.IsCanonicalV2GenerationName(name, out _), Is.True);
        }

        Assert.That(File.Exists(Path.Combine(_directory, ".lock")), Is.True);
    }

    [Test]
    public async Task WriterProcess()
    {
        var envRoot = Environment.GetEnvironmentVariable(WriterRootEnvVar);
        var targetRoot = string.IsNullOrEmpty(envRoot) ? _directory : envRoot;
        var writerId = int.TryParse(
            Environment.GetEnvironmentVariable(WriterIdEnvVar),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsedId
        )
            ? parsedId
            : 1;
        var iterations = int.TryParse(
            Environment.GetEnvironmentVariable(WriterIterationsEnvVar),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out var parsedIterations
        )
            ? parsedIterations
            : 2;

        var backend = new DirectorySaveBackend(
            targetRoot,
            NullLogger<DirectorySaveBackend>.Instance,
            TimeSpan.FromSeconds(15)
        );

        for (var iter = 1; iter <= iterations; iter++)
        {
            var docs = new Dictionary<string, byte[]>(6, StringComparer.Ordinal);
            for (var i = 0; i < 6; i++)
                docs["doc" + i.ToString(CultureInfo.InvariantCulture)] = new byte[]
                {
                    (byte)writerId,
                    (byte)iter,
                    (byte)i,
                };

            await backend.WriteAsync(new SaveBundle(1, docs));

            var readBack = await backend.ReadAsync();
            Assert.That(readBack, Is.Not.Null);
            Assert.That(readBack!.Documents.Count, Is.EqualTo(6));
            var observedWriter = readBack.Documents["doc0"][0];
            var observedIteration = readBack.Documents["doc0"][1];
            for (var i = 0; i < 6; i++)
            {
                var payload = readBack.Documents["doc" + i.ToString(CultureInfo.InvariantCulture)];
                Assert.That(payload[0], Is.EqualTo(observedWriter));
                Assert.That(payload[1], Is.EqualTo(observedIteration));
                Assert.That(payload[2], Is.EqualTo((byte)i));
            }
        }
    }

    [Test]
    public void LockContention_Cancelled_ThrowsOperationCanceledException()
    {
        Directory.CreateDirectory(_directory);
        var lockPath = Path.Combine(_directory, ".lock");
        using var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var backend = new DirectorySaveBackend(
            _directory,
            NullLogger<DirectorySaveBackend>.Instance,
            TimeSpan.FromSeconds(5)
        );
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));

        Assert.CatchAsync<OperationCanceledException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }), cts.Token)
        );
    }

    [Test]
    public void LockContention_ExceedsTimeout_ThrowsIOException()
    {
        Directory.CreateDirectory(_directory);
        var lockPath = Path.Combine(_directory, ".lock");
        using var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var backend = new DirectorySaveBackend(
            _directory,
            NullLogger<DirectorySaveBackend>.Instance,
            TimeSpan.FromMilliseconds(100)
        );

        Assert.ThrowsAsync<IOException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }))
        );
    }

    [Test]
    public async Task LockContention_AfterHolderReleases_Succeeds()
    {
        Directory.CreateDirectory(_directory);
        var lockPath = Path.Combine(_directory, ".lock");
        var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

        var releaser = Task.Run(async () =>
        {
            await Task.Delay(100).ConfigureAwait(false);
            held.Dispose();
        });

        try
        {
            var backend = new DirectorySaveBackend(
                _directory,
                NullLogger<DirectorySaveBackend>.Instance,
                TimeSpan.FromSeconds(5)
            );
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte7 }));

            var loaded = await backend.ReadAsync();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Documents["doc"], Is.EqualTo(_byte7));
        }
        finally
        {
            await releaser;
        }
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationDamaged_LogsWarningAndFallsBack()
    {
        var logger = new CaptureLogger();
        var backend = new DirectorySaveBackend(_directory, logger);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        var result = await backend.ReadAsync();

        Assert.That(result!.Documents["doc"], Is.EqualTo(_byte1));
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
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        var firstGeneration = Path.Combine(_directory, "generations", "v2-1");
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

            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte3 }));

            var result = await backend.ReadAsync();
            Assert.That(
                result!.Documents["doc"],
                Is.EqualTo(_byte3),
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
            ["🎮"] = _byte1,
            ["🎯"] = _byte2,
            ["🎮a"] = _byte3,
            ["🎮b"] = _byte4,
        };
        await backend.WriteAsync(new SaveBundle(1, documents));

        var paths = new HashSet<string>();
        foreach (var key in documents.Keys)
            paths.Add(DirectorySaveBackend.DocumentFilePath(_directory, key));
        Assert.That(
            paths,
            Has.Count.EqualTo(documents.Count),
            "keys containing surrogate pairs must map to a unique file name per key"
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
        BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(hugeLength.AsSpan(8, 4), int.MaxValue);
        await File.WriteAllBytesAsync(manifestPath, hugeLength);
        Assert.CatchAsync<IOException>(
            async () => await backend.ReadAsync(),
            "a key length beyond the remaining bytes must fail instead of reading past the buffer"
        );

        var negativeLength = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(0, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(4, 4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(negativeLength.AsSpan(8, 4), -1);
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
        var documents = new Dictionary<string, byte[]> { ["doc"] = payload, ["other"] = _byte9 };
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
            Is.EqualTo(_bytes123),
            "later edits to the caller's array must not leak into the save"
        );
        Assert.That(result.Documents["other"], Is.EqualTo(_byte9));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationManifestNegativeFormatVersion_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        var manifestPath = Path.Combine(_directory, "generations", "v2-2", "manifest.bin");
        await File.WriteAllBytesAsync(
            manifestPath,
            DirectorySaveBackend.BuildV2Manifest(-1, _docKeys, isSealed: false)
        );

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(_byte1));
    }

    [Test]
    public async Task ReadAsync_CurrentGenerationManifestEmptyKey_FallsBackToPreviousGeneration()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte1 }));
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = _byte2 }));

        var manifestPath = Path.Combine(_directory, "generations", "v2-2", "manifest.bin");
        await File.WriteAllBytesAsync(
            manifestPath,
            DirectorySaveBackend.BuildV2Manifest(1, _emptyKeys, isSealed: false)
        );

        var result = await backend.ReadAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(_byte1));
    }

    [Test]
    public async Task ConcurrentHandles_SynchronizedLockBarrier_SerializesWritesAndPreservesGenerationConsistency()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var writerA = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance, timeout);
        var writerB = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance, timeout);
        var lockPath = Path.Combine(_directory, ".lock");

        var writerAEnteredLock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWriterA = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var docsA = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc0"] = _byte1, ["doc1"] = _byte1 };
        var docsB = new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc0"] = _byte2, ["doc1"] = _byte2 };

        var writeATask = Task.Run(async () =>
            await writerA
                .WritePreparedConditionalAsync(
                    seal: false,
                    expectedGeneration: null,
                    _ =>
                    {
                        writerAEnteredLock.TrySetResult(true);
                        if (!releaseWriterA.Task.Wait(timeout))
                            throw new TimeoutException("Timed out waiting to release writer A.");
                        return new SaveBundle(1, docsA);
                    },
                    (_, written) => written
                )
                .ConfigureAwait(false)
        );

        Task<SaveWriteResult>? writeBTask = null;
        try
        {
            await writerAEnteredLock.Task.WaitAsync(timeout);

            // Lock contention must be observable on the physical .lock file while writer A holds it.
            Assert.Throws<IOException>(() =>
            {
                using var _ = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            });

            writeBTask = Task.Run(async () =>
                await writerB
                    .WriteConditionalAsync(new SaveBundle(1, docsB), expectedGeneration: 1)
                    .ConfigureAwait(false)
            );

            Assert.That(writeBTask.IsCompleted, Is.False);
            releaseWriterA.TrySetResult(true);

            var resultA = await writeATask.WaitAsync(timeout);
            var resultB = await writeBTask.WaitAsync(timeout);

            Assert.That(resultA.Stamp.Generation, Is.EqualTo(1));
            Assert.That(resultB.Stamp.Generation, Is.EqualTo(2));
        }
        finally
        {
            releaseWriterA.TrySetResult(true);
            await writeATask.WaitAsync(timeout);
            if (writeBTask is not null)
                await writeBTask.WaitAsync(timeout);
        }

        var detailed = await writerA.ReadDetailedAsync();
        Assert.That(detailed.Outcome, Is.EqualTo(SaveReadOutcome.Loaded));
        Assert.That(detailed.Metadata, Is.Not.Null);
        Assert.That(detailed.Metadata!.Generation, Is.EqualTo(2));
        Assert.That(detailed.Bundle!.Documents["doc0"], Is.EqualTo(_byte2));
        Assert.That(detailed.Bundle.Documents["doc1"], Is.EqualTo(_byte2));
    }

    [Test]
    public async Task LockContention_AfterShortTimeoutExpires_SubsequentReleaseAllowsRecoveryAndNextGeneration()
    {
        var timeout = TimeSpan.FromSeconds(5);
        Directory.CreateDirectory(_directory);
        var lockPath = Path.Combine(_directory, ".lock");
        var lockAcquired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var holderTask = Task.Run(async () =>
        {
            using var held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            lockAcquired.TrySetResult(true);
            await releaseLock.Task.WaitAsync(timeout).ConfigureAwait(false);
        });

        try
        {
            await lockAcquired.Task.WaitAsync(timeout);

            var shortBackend = new DirectorySaveBackend(
                _directory,
                NullLogger<DirectorySaveBackend>.Instance,
                TimeSpan.FromMilliseconds(50)
            );
            Assert.ThrowsAsync<IOException>(async () =>
                await shortBackend.WriteAsync(
                    new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte1 })
                )
            );

            var recoveryBackend = new DirectorySaveBackend(
                _directory,
                NullLogger<DirectorySaveBackend>.Instance,
                timeout
            );
            var recoveryWrite = Task.Run(async () =>
                await recoveryBackend
                    .WriteConditionalAsync(
                        new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte7 }),
                        expectedGeneration: null
                    )
                    .ConfigureAwait(false)
            );

            releaseLock.TrySetResult(true);
            var writeResult = await recoveryWrite.WaitAsync(timeout);
            Assert.That(writeResult.Stamp.Generation, Is.EqualTo(1));

            var loaded = await recoveryBackend.ReadDetailedAsync();
            Assert.That(loaded.Outcome, Is.EqualTo(SaveReadOutcome.Loaded));
            Assert.That(loaded.Metadata!.Generation, Is.EqualTo(1));
            Assert.That(loaded.Bundle!.Documents["doc"], Is.EqualTo(_byte7));
        }
        finally
        {
            releaseLock.TrySetResult(true);
            await holderTask.WaitAsync(timeout);
        }
    }

    [Test]
    public async Task WritePreparedConditionalAsync_PrepareFailureAndVerifyFailure_PreservesPreviousGenerationAndAllowsSubsequentWrite()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var initial = await backend.WriteConditionalAsync(
            new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte1 }),
            expectedGeneration: null
        );
        Assert.That(initial.Stamp.Generation, Is.EqualTo(1));

        Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await backend.WritePreparedConditionalAsync(
                seal: false,
                expectedGeneration: 1,
                _ => throw new InvalidOperationException("prepare boom"),
                (_, written) => written
            )
        );

        var afterPrepareFailure = await backend.ReadDetailedAsync();
        Assert.That(afterPrepareFailure.Outcome, Is.EqualTo(SaveReadOutcome.Loaded));
        Assert.That(afterPrepareFailure.Metadata!.Generation, Is.EqualTo(1));
        Assert.That(afterPrepareFailure.Bundle!.Documents["doc"], Is.EqualTo(_byte1));

        Assert.ThrowsAsync<SaveTamperDetectedException>(async () =>
            await backend.WritePreparedConditionalAsync(
                seal: false,
                expectedGeneration: 1,
                _ => new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte2 }),
                (stamp, written) =>
                {
                    if (stamp.Generation == 2)
                        throw new SaveTamperDetectedException("verify boom");
                    return written;
                }
            )
        );

        var afterVerifyFailure = await backend.ReadDetailedAsync();
        Assert.That(afterVerifyFailure.Outcome, Is.EqualTo(SaveReadOutcome.Loaded));
        Assert.That(afterVerifyFailure.Metadata!.Generation, Is.EqualTo(1));
        Assert.That(afterVerifyFailure.Bundle!.Documents["doc"], Is.EqualTo(_byte1));

        var conflict = Assert.ThrowsAsync<SaveGenerationConflictException>(async () =>
            await backend.WriteConditionalAsync(
                new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte3 }),
                expectedGeneration: 0
            )
        );
        Assert.That(conflict!.ExpectedGeneration, Is.EqualTo(0));
        Assert.That(conflict.ActualGeneration, Is.EqualTo(1));

        var recovered = await backend.WriteConditionalAsync(
            new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte2 }),
            expectedGeneration: 1
        );
        Assert.That(recovered.Stamp.Generation, Is.EqualTo(2));

        var finalRead = await backend.ReadDetailedAsync();
        Assert.That(finalRead.Outcome, Is.EqualTo(SaveReadOutcome.Loaded));
        Assert.That(finalRead.Metadata!.Generation, Is.EqualTo(2));
        Assert.That(finalRead.Bundle!.Documents["doc"], Is.EqualTo(_byte2));
    }

    [Test]
    public async Task ReadDetailedAsync_CorruptedLatestGeneration_ReportsFallbackAndSkippedGenerations()
    {
        var backend = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte1 })
        );
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = _byte2 })
        );

        File.Delete(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        var result = await backend.ReadDetailedAsync();
        Assert.That(result.Outcome, Is.EqualTo(SaveReadOutcome.LoadedFallback));
        Assert.That(result.Metadata, Is.Not.Null);
        Assert.That(result.Metadata!.FellBack, Is.True);
        Assert.That(result.Metadata.Generation, Is.EqualTo(1));
        Assert.That(result.Metadata.SkippedGenerations, Does.Contain(2L));
        Assert.That(result.Bundle!.Documents["doc"], Is.EqualTo(_byte1));
    }

    private static async Task WritePointerAsync(string root, long generation)
    {
        var bytes = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, generation);
        await File.WriteAllBytesAsync(Path.Combine(root, "current.bin"), bytes);
    }

    private static async Task CreateLegacyGenerationAsync(string root, long generation, byte[] docBytes)
    {
        var genDir = Path.Combine(root, "generations", "gen-" + generation.ToString(CultureInfo.InvariantCulture));
        var docsDir = Path.Combine(genDir, "docs");
        Directory.CreateDirectory(docsDir);
        await File.WriteAllBytesAsync(
            Path.Combine(genDir, "manifest.bin"),
            DirectorySaveBackend.BuildManifest(1, _docKeys)
        );
        await File.WriteAllBytesAsync(Path.Combine(docsDir, "doc.bin"), docBytes);
    }

    private static Process StartWriterProcess(string assemblyPath, string root, int writerId, int iterations)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.ArgumentList.Add("vstest");
        startInfo.ArgumentList.Add(assemblyPath);
        startInfo.ArgumentList.Add("--Tests:UnityKits.SaveData.Tests.DirectorySaveBackendTests.WriterProcess");
        startInfo.Environment[WriterRootEnvVar] = root;
        startInfo.Environment[WriterIdEnvVar] = writerId.ToString(CultureInfo.InvariantCulture);
        startInfo.Environment[WriterIterationsEnvVar] = iterations.ToString(CultureInfo.InvariantCulture);

        return Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start dotnet vstest child.");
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
