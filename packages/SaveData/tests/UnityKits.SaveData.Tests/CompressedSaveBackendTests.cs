using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Tests;

public class CompressedSaveBackendTests
{
    private static readonly byte[] _key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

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

    private static byte[] MakePlaintext(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++)
            data[i] = (byte)(i * 37 + 11);
        return data;
    }

    private static byte[] MakeCompressible(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++)
            data[i] = (byte)('A' + (i % 3));
        return data;
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(15)]
    [TestCase(16)]
    [TestCase(17)]
    [TestCase(32)]
    [TestCase(100)]
    [TestCase(4096)]
    public async Task WriteAsync_ThenReadAsync_RoundTripsExactBytes(int length)
    {
        var plaintext = MakePlaintext(length);
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public async Task WriteAsync_StoresBytesDifferentFromPlaintext_AndUsuallySmaller()
    {
        var plaintext = MakeCompressible(4096);
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var raw = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        Assert.That(raw, Is.Not.EqualTo(plaintext));
        Assert.That(raw.Length, Is.LessThan(plaintext.Length));
        Assert.That(raw[0], Is.EqualTo(0x01)); // FormatTag
    }

    [Test]
    public async Task Constructor_CompressionLevel_IsHonoredForFastestVsOptimal()
    {
        var plaintext = MakeCompressible(2048);

        var optimalDir = Path.Combine(_directory, "optimal");
        var fastestDir = Path.Combine(_directory, "fastest");
        Directory.CreateDirectory(optimalDir);
        Directory.CreateDirectory(fastestDir);

        var optimal = new CompressedSaveBackend(
            new DirectorySaveBackend(optimalDir, NullLogger<DirectorySaveBackend>.Instance),
            CompressionLevel.Optimal
        );
        var fastest = new CompressedSaveBackend(
            new DirectorySaveBackend(fastestDir, NullLogger<DirectorySaveBackend>.Instance),
            CompressionLevel.Fastest
        );

        await optimal.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
        await fastest.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        Assert.That((await optimal.ReadAsync())!.Documents["doc"], Is.EqualTo(plaintext));
        Assert.That((await fastest.ReadAsync())!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public void Constructor_NullInner_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new CompressedSaveBackend(null!));
    }

    [Test]
    public void Constructor_InvalidCompressionLevel_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new CompressedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                (CompressionLevel)99
            )
        );
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.That(await backend.ReadAsync(), Is.Null);
    }

    [Test]
    public void WriteAsync_NullBundle_Throws()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.WriteAsync(null!));
    }

    [Test]
    public async Task MultiDocument_RoundTripsIndependently()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]>
                {
                    ["a"] = MakePlaintext(10),
                    ["b"] = MakeCompressible(64),
                    ["c"] = MakePlaintext(0),
                }
            )
        );

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["a"], Is.EqualTo(MakePlaintext(10)));
        Assert.That(result.Documents["b"], Is.EqualTo(MakeCompressible(64)));
        Assert.That(result.Documents["c"], Is.EqualTo(MakePlaintext(0)));
    }

    [Test]
    public async Task WriteAsync_ThenSecondWrite_Overwrites()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(8) }));
        var next = MakeCompressible(128);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = next }));

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(next));
    }

    [Test]
    public async Task ReadAsync_TooShortPayload_ThrowsInvalidDataException()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(10) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        await File.WriteAllBytesAsync(path, new byte[] { 0x01, 0x00 }); // 5バイトのヘッダーより短いです

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_UnknownFormatTag_ThrowsInvalidDataException()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(10) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        raw[0] = 0xFF;
        await File.WriteAllBytesAsync(path, raw);

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_CorruptedDeflateBody_Throws()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakeCompressible(256) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        for (var i = 5; i < raw.Length; i++)
            raw[i] ^= 0xA5;
        await File.WriteAllBytesAsync(path, raw);

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ChainedWithDirectory_SessionRoundTrip()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        var writer = new TestSaveSession(backend);
        var player = writer.AddDocument("player", () => new SamplePlayerData(1, "New"));
        player.Update(_ => new SamplePlayerData(8, "Cmp"));
        await writer.CommitAsync();

        var reader = new TestSaveSession(
            new CompressedSaveBackend(new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance))
        );
        var player2 = reader.AddDocument("player", () => new SamplePlayerData(0, ""));
        await reader.LoadAsync();
        Assert.That(player2.Value, Is.EqualTo(new SamplePlayerData(8, "Cmp")));
    }

    [Test]
    public async Task StackedWithEncrypted_CompressThenEncrypt_RoundTrips()
    {
        EncryptedSaveBackend backend = new EncryptedSaveBackend(
            new CompressedSaveBackend(new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)),
            _key
        );

        var plaintext = MakeCompressible(2048);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));

        var raw = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));
        Assert.That(raw, Is.Not.EqualTo(plaintext));
        Assert.That(raw[0], Is.EqualTo(0x01)); // EncryptedSaveBackend FormatTag
    }

    [Test]
    public async Task WriteAsync_DoesNotMutateInputPayloads()
    {
        var first = MakePlaintext(100);
        var second = MakeCompressible(300);
        var firstCopy = (byte[])first.Clone();
        var secondCopy = (byte[])second.Clone();
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["a"] = first, ["b"] = second }));

        Assert.That(first, Is.EqualTo(firstCopy), "the write path must not rewrite the caller's input array");
        Assert.That(second, Is.EqualTo(secondCopy), "the write path must not rewrite the caller's input array");
        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["a"], Is.EqualTo(firstCopy));
        Assert.That(result.Documents["b"], Is.EqualTo(secondCopy));
    }

    [Test]
    public async Task WriteAsync_EmptyPayload_ProducesHeaderOnlyAndRoundTrips()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = Array.Empty<byte>() }));

        var raw = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));
        Assert.That(raw.Length, Is.EqualTo(5), "an empty plaintext compresses to the header alone");
        Assert.That(raw[0], Is.EqualTo(0x01)); // FormatTag
        Assert.That(System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(1, 4)), Is.EqualTo(0u));

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(Array.Empty<byte>()));
    }

    [Test]
    public async Task ReadAsync_ZeroLengthPayloadWithDeflateBody_ThrowsInvalidDataException()
    {
        var inner = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var backend = new CompressedSaveBackend(inner);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(1, 4), 0);
        await File.WriteAllBytesAsync(path, raw);

        Assert.ThrowsAsync<InvalidDataException>(
            async () => await backend.ReadAsync(),
            "a payload declaring length 0 but carrying a deflate body is corrupt"
        );
    }

    [Test]
    public async Task ReadAsync_TrailingBytesAfterDeflate_ThrowsInvalidDataException()
    {
        var inner = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        var backend = new CompressedSaveBackend(inner);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(64) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(1, 4), 32);
        await File.WriteAllBytesAsync(path, raw);

        Assert.ThrowsAsync<InvalidDataException>(
            async () => await backend.ReadAsync(),
            "a payload whose deflate body inflates past the declared length is corrupt"
        );
    }

    [Test]
    public async Task FormatVersion_IsPreserved()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(7, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(4) }));

        var result = await backend.ReadAsync();
        Assert.That(result!.FormatVersion, Is.EqualTo(7));
    }

    [Test]
    public async Task Constructor_SmallestSize_RoundTripsExactBytes()
    {
        var plaintext = MakeCompressible(2048);
        using var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            CompressionLevel.SmallestSize
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public async Task ReadAsync_DeclaredLengthExceedsSafetyCap_ThrowsInvalidDataException()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakeCompressible(64) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        const uint overCap = (512u * 1024u * 1024u) + 1u;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(1, 4), overCap);
        await File.WriteAllBytesAsync(path, raw);

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_TruncatedDeflateStream_ThrowsInvalidDataException()
    {
        var backend = new CompressedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance)
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(1024) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        var truncated = new byte[Math.Max(6, raw.Length / 2)];
        Array.Copy(raw, truncated, truncated.Length);
        await File.WriteAllBytesAsync(path, truncated);

        Assert.ThrowsAsync<InvalidDataException>(async () => await backend.ReadAsync());
    }

    [Test]
    public void Dispose_DisposesInnerEncryptedSaveBackend()
    {
        var encrypted = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        var compressed = new CompressedSaveBackend(encrypted);

        compressed.Dispose();

        Assert.ThrowsAsync<ObjectDisposedException>(async () => await encrypted.ReadAsync());
    }

    [Test]
    public async Task StackedWithEncrypted_BothOrders_RoundTripAndBindSlotSeal()
    {
        var plaintext = MakeCompressible(1024);

        var orderADir = Path.Combine(_directory, "compress-inner-encrypt-outer");
        using (
            var backendA = new EncryptedSaveBackend(new CompressedSaveBackend(new SlotSaveBackend(orderADir, 1)), _key)
        )
        {
            await backendA.WriteAsync(new SaveBundle(2, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
            var loaded = await backendA.ReadAsync();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.FormatVersion, Is.EqualTo(2));
            Assert.That(loaded.Documents["doc"], Is.EqualTo(plaintext));
        }

        CopyDirectory(Path.Combine(orderADir, "slot_1"), Path.Combine(orderADir, "slot_2"));
        using (
            var wrongSlotA = new EncryptedSaveBackend(
                new CompressedSaveBackend(new SlotSaveBackend(orderADir, 2)),
                _key
            )
        )
            Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await wrongSlotA.ReadAsync());

        var orderBDir = Path.Combine(_directory, "encrypt-inner-compress-outer");
        using (
            var backendB = new CompressedSaveBackend(new EncryptedSaveBackend(new SlotSaveBackend(orderBDir, 1), _key))
        )
        {
            await backendB.WriteAsync(new SaveBundle(3, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
            var loaded = await backendB.ReadAsync();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.FormatVersion, Is.EqualTo(3));
            Assert.That(loaded.Documents["doc"], Is.EqualTo(plaintext));
        }

        CopyDirectory(Path.Combine(orderBDir, "slot_1"), Path.Combine(orderBDir, "slot_2"));
        using (
            var wrongSlotB = new CompressedSaveBackend(
                new EncryptedSaveBackend(new SlotSaveBackend(orderBDir, 2), _key)
            )
        )
            Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await wrongSlotB.ReadAsync());

        using (var memOrderA = new EncryptedSaveBackend(new CompressedSaveBackend(new InMemorySaveBackend()), _key))
        {
            await memOrderA.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
            Assert.That((await memOrderA.ReadAsync())!.Documents["doc"], Is.EqualTo(plaintext));
        }

        using (var memOrderB = new CompressedSaveBackend(new EncryptedSaveBackend(new InMemorySaveBackend(), _key)))
        {
            await memOrderB.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
            Assert.That((await memOrderB.ReadAsync())!.Documents["doc"], Is.EqualTo(plaintext));
        }
    }

    [Test]
    public async Task Dispose_ZeroForwardsAfterDispose_AndDefersInnerDisposeUntilInFlightCompletes()
    {
        var probe = new BlockingProbeBackend();
        var backend = new CompressedSaveBackend(probe);

        var inFlight = backend.ReadAsync().AsTask();
        await probe.ReadEntered.Task;

        var disposeTask = backend.DisposeAsync().AsTask();
        Assert.That(probe.DisposeCount, Is.EqualTo(0));
        Assert.That(disposeTask.IsCompleted, Is.False);

        var callsBeforeRejected = probe.TotalCalls;
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await backend.ReadAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]>()))
        );
        Assert.ThrowsAsync<ObjectDisposedException>(async () => await backend.ReadVerifiedAsync((_, b) => b));
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await backend.WritePreparedAsync(
                false,
                _ => new SaveBundle(1, new Dictionary<string, byte[]>()),
                (_, b) => b
            )
        );
        Assert.That(probe.TotalCalls, Is.EqualTo(callsBeforeRejected));

        probe.ReleaseRead.TrySetResult(null);
        var result = await inFlight;
        Assert.That(result, Is.Null);

        await disposeTask;
        Assert.That(probe.DisposeCount, Is.EqualTo(1));

        backend.Dispose();
        await backend.DisposeAsync();
        Assert.That(probe.DisposeCount, Is.EqualTo(1));
    }

    [Test]
    public async Task WithCompressionAndEncryption_TamperedCiphertext_AuthenticatesBeforeDecompressing()
    {
        var plaintext = MakeCompressible(512);
        using (var writer = SaveBackend.Directory(_directory).WithCompressionAndEncryption(_key))
        {
            await writer.WriteAsync(
                new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = plaintext })
            );
        }

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[bytes.Length - 1] ^= 0xFF;
        await File.WriteAllBytesAsync(path, bytes);

        using var reader = SaveBackend.Directory(_directory).WithCompressionAndEncryption(_key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task DisposeAsync_InnerDisposeFailure_SharedAcrossAllWaiters()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var probe = new FailingDisposeProbeBackend();
        var backend = new CompressedSaveBackend(probe);

        var inFlight = backend.ReadAsync().AsTask();
        await probe.ReadEntered.Task.WaitAsync(timeout);

        var waiter1 = backend.DisposeAsync().AsTask();
        var waiter2 = backend.DisposeAsync().AsTask();

        probe.ReleaseRead.TrySetResult(null);
        await inFlight.WaitAsync(timeout);

        var ex1 = Assert.ThrowsAsync<InvalidOperationException>(async () => await waiter1.WaitAsync(timeout));
        var ex2 = Assert.ThrowsAsync<InvalidOperationException>(async () => await waiter2.WaitAsync(timeout));
        var ex3 = Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await backend.DisposeAsync().AsTask().WaitAsync(timeout)
        );

        Assert.That(ex1!.Message, Is.EqualTo("inner dispose failed"));
        Assert.That(ex2!.Message, Is.EqualTo("inner dispose failed"));
        Assert.That(ex3!.Message, Is.EqualTo("inner dispose failed"));
        Assert.That(probe.DisposeCount, Is.EqualTo(1));
    }

    private sealed class FailingDisposeProbeBackend : ISaveBackend, IAsyncDisposable
    {
        private int _disposeCount;

        public TaskCompletionSource<bool> ReadEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<SaveBundle?> ReleaseRead { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
        {
            ReadEntered.TrySetResult(true);
            return await ReleaseRead.Task.ConfigureAwait(false);
        }

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) => default;

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref _disposeCount);
            return ValueTask.FromException(new InvalidOperationException("inner dispose failed"));
        }
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);
        foreach (var file in Directory.GetFiles(sourceDir))
            File.Copy(file, Path.Combine(destinationDir, Path.GetFileName(file)), overwrite: true);
        foreach (var subDir in Directory.GetDirectories(sourceDir))
            CopyDirectory(subDir, Path.Combine(destinationDir, Path.GetFileName(subDir)));
    }

    private sealed class BlockingProbeBackend : ISaveBackend, IDisposable, IAsyncDisposable
    {
        private int _totalCalls;
        private int _disposeCount;

        public TaskCompletionSource<bool> ReadEntered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource<SaveBundle?> ReleaseRead { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int TotalCalls => Volatile.Read(ref _totalCalls);

        public int DisposeCount => Volatile.Read(ref _disposeCount);

        public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _totalCalls);
            ReadEntered.TrySetResult(true);
            return await ReleaseRead.Task.ConfigureAwait(false);
        }

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _totalCalls);
            return default;
        }

        public void Dispose() => Interlocked.Increment(ref _disposeCount);

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref _disposeCount);
            return default;
        }
    }
}
