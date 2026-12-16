using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Tests;

public class EncryptedSaveBackendTests
{
    private static readonly byte[] _key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] _otherKey = Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray();
    private static readonly string[] _docOnlyKeys = { "doc" };
    private static readonly string[] _aAndSealKeys = { "a", "~seal" };
    private static readonly string[] _abAndSealKeys = { "a", "b", "~seal" };
    private static readonly string[] _alphaBetaKeys = { "alpha", "beta" };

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

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(15)]
    [TestCase(16)]
    [TestCase(17)]
    [TestCase(32)]
    [TestCase(100)]
    public async Task WriteAsync_ThenReadAsync_RoundTripsExactBytes(int length)
    {
        var plaintext = MakePlaintext(length);
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
        var result = await backend.ReadAsync();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public async Task WriteAsync_StoresCiphertextDifferentFromPlaintext()
    {
        var plaintext = MakePlaintext(64);
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var raw = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));

        Assert.That(raw, Is.Not.EqualTo(plaintext));
        Assert.That(raw.Length, Is.GreaterThanOrEqualTo(1 + 16 + 32));
    }

    [Test]
    public async Task ReadAsync_TamperedPayload_ThrowsSaveTamperDetectedException()
    {
        var plaintext = MakePlaintext(64);
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        raw[raw.Length - 1] ^= 0xFF; // HMAC タグの中のバイトを1つひっくり返します
        await File.WriteAllBytesAsync(path, raw);

        var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_WrongKey_ThrowsSaveTamperDetectedException()
    {
        var plaintext = MakePlaintext(64);
        var writer = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _otherKey
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_TooShortPayload_ThrowsSaveTamperDetectedException()
    {
        var plaintext = MakePlaintext(10);
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        await File.WriteAllBytesAsync(path, new byte[10]); // 最小の49バイトのデータより短いです

        var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_SwappedDocumentCiphertexts_ThrowsSaveTamperDetectedException()
    {
        var plaintextA = MakePlaintext(20);
        var plaintextB = MakePlaintext(21);
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["gold"] = plaintextA, ["score"] = plaintextB })
        );

        var goldPath = DirectorySaveBackend.DocumentFilePath(_directory, "gold");
        var scorePath = DirectorySaveBackend.DocumentFilePath(_directory, "score");
        var goldBytes = await File.ReadAllBytesAsync(goldPath);
        var scoreBytes = await File.ReadAllBytesAsync(scorePath);
        await File.WriteAllBytesAsync(goldPath, scoreBytes);
        await File.WriteAllBytesAsync(scorePath, goldBytes);

        var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task PassphraseConstructor_RoundTripsExactBytes()
    {
        var plaintext = MakePlaintext(50);
        var writer = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            "correct horse battery staple"
        );
        await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            "correct horse battery staple"
        );
        var result = await reader.ReadAsync();

        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public void Constructor_NullInner_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new EncryptedSaveBackend(null!, _key));
    }

    [Test]
    public void Constructor_EmptyKey_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                Array.Empty<byte>()
            )
        );
    }

    [Test]
    public void Constructor_EmptyPassphrase_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() =>
            new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                string.Empty
            )
        );
    }

    [Test]
    public void Constructor_NullKey_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                (byte[])null!
            )
        );
    }

    [Test]
    public void Constructor_NullPassphrase_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() =>
            new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                (string)null!
            )
        );
    }

    [Test]
    public async Task ReadAsync_NoSave_ReturnsNull()
    {
        using var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.That(await backend.ReadAsync(), Is.Null);
    }

    [Test]
    public async Task WriteAsync_NullBundle_Throws()
    {
        using var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<ArgumentNullException>(async () => await backend.WriteAsync(null!));
    }

    [Test]
    public async Task ReadAsync_FormatVersionTamper_ThrowsSaveTamperDetectedException()
    {
        using (
            var writer = new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                _key
            )
        )
        {
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));
        }

        var manifestPath = Path.Combine(_directory, "generations", "v2-1", "manifest.bin");
        var manifestBytes = await File.ReadAllBytesAsync(manifestPath);
        BinaryPrimitives.WriteInt32LittleEndian(manifestBytes.AsSpan(9, 4), 2);
        await File.WriteAllBytesAsync(manifestPath, manifestBytes);

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task MultiDocument_RoundTripsIndependently()
    {
        using var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(
            new SaveBundle(
                1,
                new Dictionary<string, byte[]>
                {
                    ["a"] = MakePlaintext(10),
                    ["b"] = MakePlaintext(20),
                    ["c"] = MakePlaintext(0),
                }
            )
        );

        var result = await backend.ReadAsync();
        Assert.That(result!.Documents["a"], Is.EqualTo(MakePlaintext(10)));
        Assert.That(result.Documents["b"], Is.EqualTo(MakePlaintext(20)));
        Assert.That(result.Documents["c"], Is.EqualTo(MakePlaintext(0)));
    }

    [Test]
    public async Task PassphraseConstructor_WrongPassphrase_ThrowsSaveTamperDetectedException()
    {
        using (
            var writer = new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                "correct horse battery staple"
            )
        )
        {
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(16) }));
        }

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            "wrong passphrase"
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task Passphrase_TwoSavesOfSamePlaintext_UseDifferentRandomSalts()
    {
        var plaintext = MakePlaintext(32);
        var dirA = Path.Combine(_directory, "a");
        var dirB = Path.Combine(_directory, "b");

        using (
            var writerA = new EncryptedSaveBackend(
                new DirectorySaveBackend(dirA, NullLogger<DirectorySaveBackend>.Instance),
                "correct horse battery staple"
            )
        )
            await writerA.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));
        using (
            var writerB = new EncryptedSaveBackend(
                new DirectorySaveBackend(dirB, NullLogger<DirectorySaveBackend>.Instance),
                "correct horse battery staple"
            )
        )
            await writerB.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = plaintext }));

        var rawA = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(dirA, "doc"));
        var rawB = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(dirB, "doc"));

        Assert.That(rawA[0], Is.EqualTo((byte)0x02));
        Assert.That(rawA.AsSpan(1, 16).ToArray(), Is.Not.EqualTo(rawB.AsSpan(1, 16).ToArray()));
        Assert.That(rawA, Is.Not.EqualTo(rawB));

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(dirA, NullLogger<DirectorySaveBackend>.Instance),
            "correct horse battery staple"
        );
        var result = await reader.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public async Task ReadAsync_TamperedSalt_ThrowsSaveTamperDetectedException()
    {
        const string passphrase = "correct horse battery staple";
        using (
            var writer = new EncryptedSaveBackend(
                new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
                passphrase
            )
        )
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        Assert.That(raw[0], Is.EqualTo((byte)0x02));
        raw[1] ^= 0xFF; // ソルトの最初のバイトをひっくり返します
        await File.WriteAllBytesAsync(path, raw);

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            passphrase
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(
            async () => await reader.ReadAsync(),
            "a rewritten salt changes the derived keys, so the MAC must fail"
        );
    }

    [Test]
    public async Task Protect_DirectCall_UsesPerDocumentSalt()
    {
        const string passphrase = "correct horse battery staple";
        using var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            passphrase
        );
        var plaintext = MakePlaintext(24);

        var first = InvokeProtect(backend, 1, "doc", plaintext);
        var second = InvokeProtect(backend, 1, "doc", plaintext);

        Assert.That(first[0], Is.EqualTo((byte)0x02));
        Assert.That(second[0], Is.EqualTo((byte)0x02));
        Assert.That(
            first.AsSpan(1, 16).ToArray(),
            Is.Not.EqualTo(second.AsSpan(1, 16).ToArray()),
            "each direct Protect call must mint its own salt, unlike WriteAsync which shares one salt per bundle"
        );

        var roundtripDirectory = Path.Combine(_directory, "roundtrip");
        var docsDirectory = Path.Combine(roundtripDirectory, "docs");
        Directory.CreateDirectory(docsDirectory);
        await File.WriteAllBytesAsync(
            Path.Combine(roundtripDirectory, "manifest.bin"),
            DirectorySaveBackend.BuildManifest(1, _docOnlyKeys)
        );
        await File.WriteAllBytesAsync(Path.Combine(docsDirectory, DirectorySaveBackend.ToFileName("doc")), first);

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(roundtripDirectory, NullLogger<DirectorySaveBackend>.Instance),
            passphrase
        );
        var result = await reader.ReadAsync();
        Assert.That(result!.Documents["doc"], Is.EqualTo(plaintext));
    }

    private static byte[] InvokeProtect(
        EncryptedSaveBackend backend,
        int formatVersion,
        string documentKey,
        byte[] plaintext
    )
    {
        var method = typeof(EncryptedSaveBackend).GetMethod(
            "Protect",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic
        );
        Assert.That(method, Is.Not.Null, "EncryptedSaveBackend.Protect must exist for direct per-document protection");
        return (byte[])method!.Invoke(backend, new object[] { formatVersion, documentKey, plaintext })!;
    }

    [Test]
    public async Task KeyConstructor_PayloadKeepsV1FormatTag()
    {
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(16) }));

        var raw = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));
        Assert.That(raw[0], Is.EqualTo((byte)0x01));
    }

    [Test]
    public async Task ReadAsync_TamperedIv_ThrowsSaveTamperDetectedException()
    {
        using var writer = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        raw[1] ^= 0xFF; // IV 先頭バイト
        await File.WriteAllBytesAsync(path, raw);

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_TamperedCiphertextBody_ThrowsSaveTamperDetectedException()
    {
        using var writer = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        var path = DirectorySaveBackend.DocumentFilePath(_directory, "doc");
        var raw = await File.ReadAllBytesAsync(path);
        raw[1 + 16] ^= 0xFF; // 暗号文ボディ先頭バイト
        await File.WriteAllBytesAsync(path, raw);

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_ZeroBytePayload_ThrowsSaveTamperDetectedException()
    {
        var inner = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await inner.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = Array.Empty<byte>() }));

        using var reader = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_KeyAndPassphraseModeMismatch_ThrowsSaveTamperDetectedException()
    {
        var keyDir = Path.Combine(_directory, "key-written");
        using (
            var writer = new EncryptedSaveBackend(
                new DirectorySaveBackend(keyDir, NullLogger<DirectorySaveBackend>.Instance),
                _key
            )
        )
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        using (
            var reader = new EncryptedSaveBackend(
                new DirectorySaveBackend(keyDir, NullLogger<DirectorySaveBackend>.Instance),
                "passphrase"
            )
        )
            Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());

        var passDir = Path.Combine(_directory, "passphrase-written");
        using (
            var writer = new EncryptedSaveBackend(
                new DirectorySaveBackend(passDir, NullLogger<DirectorySaveBackend>.Instance),
                "passphrase"
            )
        )
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));

        using (
            var reader = new EncryptedSaveBackend(
                new DirectorySaveBackend(passDir, NullLogger<DirectorySaveBackend>.Instance),
                _key
            )
        )
            Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public void ReadAndWriteAsync_AfterDispose_ThrowObjectDisposedException()
    {
        var backend = new EncryptedSaveBackend(
            new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance),
            _key
        );
        backend.Dispose();

        Assert.ThrowsAsync<ObjectDisposedException>(async () => await backend.ReadAsync());
        Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(8) }))
        );
    }

    [Test]
    public async Task EmptyBundle_KeyAndPassphrase_RoundTripAndStoreSeal()
    {
        var keyDir = Path.Combine(_directory, "empty-key");
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(keyDir), _key))
            await writer.WriteAsync(new SaveBundle(3, new Dictionary<string, byte[]>()));

        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(keyDir, "~seal")), Is.True);

        using (var reader = new EncryptedSaveBackend(new DirectorySaveBackend(keyDir), _key))
        {
            var result = await reader.ReadAsync();
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.FormatVersion, Is.EqualTo(3));
            Assert.That(result.Documents, Is.Empty);
        }

        var passDir = Path.Combine(_directory, "empty-passphrase");
        const string passphrase = "empty bundle passphrase";
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(passDir), passphrase))
            await writer.WriteAsync(new SaveBundle(4, new Dictionary<string, byte[]>()));

        Assert.That(File.Exists(DirectorySaveBackend.DocumentFilePath(passDir, "~seal")), Is.True);

        using (var reader = new EncryptedSaveBackend(new DirectorySaveBackend(passDir), passphrase))
        {
            var result = await reader.ReadAsync();
            Assert.That(result, Is.Not.Null);
            Assert.That(result!.FormatVersion, Is.EqualTo(4));
            Assert.That(result.Documents, Is.Empty);
        }
    }

    [Test]
    public async Task ReadAsync_OldGenerationDocumentSwap_ThrowsSaveTamperDetectedException()
    {
        using var backend = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(24) }));

        var gen1DocPath = Path.Combine(
            _directory,
            "generations",
            "v2-1",
            "docs",
            DirectorySaveBackend.ToHashedFileName("doc")
        );
        var gen1Ciphertext = await File.ReadAllBytesAsync(gen1DocPath);

        await backend.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(40) }));

        Directory.Delete(Path.Combine(_directory, "generations", "v2-1"), recursive: true);

        var gen2DocPath = Path.Combine(
            _directory,
            "generations",
            "v2-2",
            "docs",
            DirectorySaveBackend.ToHashedFileName("doc")
        );
        await File.WriteAllBytesAsync(gen2DocPath, gen1Ciphertext);

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_MissingDocument_ThrowsSaveTamperDetectedException()
    {
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
        {
            await writer.WriteAsync(
                new SaveBundle(
                    1,
                    new Dictionary<string, byte[]> { ["a"] = MakePlaintext(16), ["b"] = MakePlaintext(20) }
                )
            );
        }

        var genDir = Path.Combine(_directory, "generations", "v2-1");
        File.Delete(Path.Combine(genDir, "docs", DirectorySaveBackend.ToHashedFileName("b")));
        await File.WriteAllBytesAsync(
            Path.Combine(genDir, "manifest.bin"),
            DirectorySaveBackend.BuildV2Manifest(1, _aAndSealKeys, isSealed: true)
        );

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_ExtraDocumentAdded_ThrowsSaveTamperDetectedException()
    {
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
        {
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["a"] = MakePlaintext(16) }));
        }

        var otherDir = Path.Combine(_directory, "other");
        using (var otherWriter = new EncryptedSaveBackend(new DirectorySaveBackend(otherDir), _key))
        {
            await otherWriter.WriteAsync(
                new SaveBundle(1, new Dictionary<string, byte[]> { ["b"] = MakePlaintext(24) })
            );
        }

        var extraCiphertext = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(otherDir, "b"));
        var genDir = Path.Combine(_directory, "generations", "v2-1");
        await File.WriteAllBytesAsync(
            Path.Combine(genDir, "docs", DirectorySaveBackend.ToHashedFileName("b")),
            extraCiphertext
        );
        await File.WriteAllBytesAsync(
            Path.Combine(genDir, "manifest.bin"),
            DirectorySaveBackend.BuildV2Manifest(1, _abAndSealKeys, isSealed: true)
        );

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_CrossSlotCopy_ThrowsSaveTamperDetectedException()
    {
        using (var slot0 = new EncryptedSaveBackend(new SlotSaveBackend(_directory, 0), _key))
        {
            await slot0.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));
        }

        CopyDirectory(Path.Combine(_directory, "slot_0"), Path.Combine(_directory, "slot_1"));

        using var slot1 = new EncryptedSaveBackend(new SlotSaveBackend(_directory, 1), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await slot1.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_GenerationNumberTamper_ThrowsSaveTamperDetectedException()
    {
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
        {
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));
        }

        var generationsDir = Path.Combine(_directory, "generations");
        Directory.Move(Path.Combine(generationsDir, "v2-1"), Path.Combine(generationsDir, "v2-2"));
        var pointerPath = Path.Combine(_directory, "current.bin");
        if (File.Exists(pointerPath))
            File.Delete(pointerPath);

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task ReadAsync_SealRemoved_ThrowsSaveTamperDetectedException()
    {
        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
        {
            await writer.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = MakePlaintext(32) }));
        }

        var genDir = Path.Combine(_directory, "generations", "v2-1");
        File.Delete(Path.Combine(genDir, "docs", DirectorySaveBackend.ToHashedFileName("~seal")));
        await File.WriteAllBytesAsync(
            Path.Combine(genDir, "manifest.bin"),
            DirectorySaveBackend.BuildV2Manifest(1, _docOnlyKeys, isSealed: true)
        );

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await reader.ReadAsync());
    }

    [Test]
    public async Task TildePrefixedUserKeys_RoundTrip_AndNonCanonicalKeyRejected()
    {
        var input = new Dictionary<string, byte[]>
        {
            ["~seal"] = MakePlaintext(12),
            ["~"] = MakePlaintext(7),
            ["~custom"] = MakePlaintext(19),
            ["~~nested"] = MakePlaintext(23),
            ["normal"] = MakePlaintext(15),
        };

        using (var writer = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
            await writer.WriteAsync(new SaveBundle(2, input));

        using (var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key))
        {
            var loaded = await reader.ReadAsync();
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Documents.Count, Is.EqualTo(input.Count));
            foreach (var pair in input)
                Assert.That(loaded.Documents[pair.Key], Is.EqualTo(pair.Value));
        }

        var memory = new InMemorySaveBackend();
        using var memEncrypted = new EncryptedSaveBackend(memory, _key);
        await memEncrypted.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["ok"] = MakePlaintext(8) }));

        Assert.That(memory.TryGetBundle(out var stored), Is.True);
        var mutated = new Dictionary<string, byte[]>(stored!.Documents, StringComparer.Ordinal)
        {
            ["~bogus"] = stored.Documents["ok"],
        };
        await memory.WriteAsync(new SaveBundle(stored.FormatVersion, mutated));

        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await memEncrypted.ReadAsync());
    }

    [Test]
    public async Task InMemoryBackend_BothModes_RoundTripAndDetectTampering()
    {
        var memoryKey = new InMemorySaveBackend();
        using var keyBackend = new EncryptedSaveBackend(memoryKey, _key);
        await keyBackend.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]> { ["a"] = MakePlaintext(11), ["b"] = MakePlaintext(13) })
        );
        var loadedKey = await keyBackend.ReadAsync();
        Assert.That(loadedKey!.Documents["a"], Is.EqualTo(MakePlaintext(11)));
        Assert.That(loadedKey.Documents["b"], Is.EqualTo(MakePlaintext(13)));

        Assert.That(memoryKey.TryGetBundle(out var stored), Is.True);
        var withoutSeal = new Dictionary<string, byte[]>(stored!.Documents, StringComparer.Ordinal);
        withoutSeal.Remove("~seal");
        await memoryKey.WriteAsync(new SaveBundle(stored.FormatVersion, withoutSeal));
        Assert.ThrowsAsync<SaveTamperDetectedException>(async () => await keyBackend.ReadAsync());

        var memoryPass = new InMemorySaveBackend();
        using var passBackend = new EncryptedSaveBackend(memoryPass, "in-memory passphrase");
        await passBackend.WriteAsync(new SaveBundle(2, new Dictionary<string, byte[]>()));
        var loadedPass = await passBackend.ReadAsync();
        Assert.That(loadedPass, Is.Not.Null);
        Assert.That(loadedPass!.FormatVersion, Is.EqualTo(2));
        Assert.That(loadedPass.Documents, Is.Empty);
    }

    [Test]
    public async Task ReadAsync_LegacyGenerationLayout_ReadsPerDocumentProtectedFiles()
    {
        using var helper = new EncryptedSaveBackend(new InMemorySaveBackend(), _key);
        var plaintextA = MakePlaintext(18);
        var plaintextB = MakePlaintext(27);
        var legacyA = InvokeProtect(helper, 1, "alpha", plaintextA);
        var legacyB = InvokeProtect(helper, 1, "beta", plaintextB);

        var gen1Dir = Path.Combine(_directory, "generations", "gen-1");
        var docsDir = Path.Combine(gen1Dir, "docs");
        Directory.CreateDirectory(docsDir);
        await File.WriteAllBytesAsync(
            Path.Combine(gen1Dir, "manifest.bin"),
            DirectorySaveBackend.BuildManifest(1, _alphaBetaKeys)
        );
        await File.WriteAllBytesAsync(Path.Combine(docsDir, DirectorySaveBackend.ToFileName("alpha")), legacyA);
        await File.WriteAllBytesAsync(Path.Combine(docsDir, DirectorySaveBackend.ToFileName("beta")), legacyB);

        using var reader = new EncryptedSaveBackend(new DirectorySaveBackend(_directory), _key);
        var loaded = await reader.ReadAsync();

        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Documents["alpha"], Is.EqualTo(plaintextA));
        Assert.That(loaded.Documents["beta"], Is.EqualTo(plaintextB));
    }

    [Test]
    public async Task Dispose_ZeroForwardsAfterDispose_AndDefersInnerDisposeUntilInFlightCompletes()
    {
        var probe = new BlockingProbeBackend();
        var backend = new EncryptedSaveBackend(probe, _key, allowStandalone: true);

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
                true,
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
    public async Task Constructor_NaiveNonGenerationWrapper_RejectedUnlessAllowStandaloneOptIn()
    {
        var naive = new NaiveSaveBackendWrapper(new InMemorySaveBackend());

        Assert.Throws<ArgumentException>(() => new EncryptedSaveBackend(naive, _key));
        Assert.Throws<ArgumentException>(() => naive.WithEncryption(_key));

        using var standalone = new EncryptedSaveBackend(naive, _key, allowStandalone: true);
        Assert.That(standalone.IsGenerationBound, Is.False);

        var plaintext = MakePlaintext(24);
        await standalone.WriteAsync(
            new SaveBundle(1, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["doc"] = plaintext })
        );
        var loaded = await standalone.ReadAsync();
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Documents["doc"], Is.EqualTo(plaintext));

        using var viaFluent = naive.WithStandaloneEncryption(_key);
        Assert.That(viaFluent.IsGenerationBound, Is.False);
        var loadedFluent = await viaFluent.ReadAsync();
        Assert.That(loadedFluent!.Documents["doc"], Is.EqualTo(plaintext));
    }

    [Test]
    public async Task DisposeAsync_InnerDisposeFailure_SharedAcrossAllWaiters()
    {
        var timeout = TimeSpan.FromSeconds(5);
        var probe = new FailingDisposeProbeBackend();
        var backend = new EncryptedSaveBackend(probe, _key, allowStandalone: true);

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

    private sealed class NaiveSaveBackendWrapper : ISaveBackend
    {
        private readonly ISaveBackend _inner;

        public NaiveSaveBackendWrapper(ISaveBackend inner)
        {
            _inner = inner;
        }

        public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(cancellationToken);

        public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
            _inner.WriteAsync(bundle, cancellationToken);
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
