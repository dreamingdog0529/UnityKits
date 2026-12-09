using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using UnityKits.SaveData.Persistence;

namespace UnityKits.SaveData.Tests;

public class EncryptedSaveBackendTests
{
    private static readonly byte[] _key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] _otherKey = Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray();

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

        var docs = await File.ReadAllBytesAsync(DirectorySaveBackend.DocumentFilePath(_directory, "doc"));
        var inner = new DirectorySaveBackend(_directory, NullLogger<DirectorySaveBackend>.Instance);
        await inner.WriteAsync(new SaveBundle(2, new Dictionary<string, byte[]> { ["doc"] = docs }));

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
        var inner = new DirectorySaveBackend(roundtripDirectory, NullLogger<DirectorySaveBackend>.Instance);
        await inner.WriteAsync(new SaveBundle(1, new Dictionary<string, byte[]> { ["doc"] = first }));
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
}
