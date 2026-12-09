using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

// AesGcm は Unity IL2CPP で PlatformNotSupportedException が起きる環境があるため、
// AES-256-CBC + PKCS7 + Encrypt-then-MAC (HMAC-SHA256) を採用する。
public sealed class EncryptedSaveBackend : ISaveBackend, IDisposable
{
    private const byte FormatTagKey = 0x01;
    private const byte FormatTagPassphrase = 0x02;
    private const int SaltSize = 16;
    private const int IvSize = 16;
    private const int MinBlockSize = 16;
    private const int TagSize = 32;
    private const int MinKeyPayloadSize = 1 + IvSize + MinBlockSize + TagSize;
    private const int MinPassphrasePayloadSize = 1 + SaltSize + IvSize + MinBlockSize + TagSize;
    private const int Pbkdf2Iterations = 210_000; // OWASP 2023 PBKDF2-HMAC-SHA256
    private const int MaxStackKeyBytes = 256;

    private static readonly byte[] _aesInfo = Encoding.UTF8.GetBytes("UnityKits.SaveData.v1.AES");
    private static readonly byte[] _hmacInfo = Encoding.UTF8.GetBytes("UnityKits.SaveData.v1.HMAC");

    private readonly ISaveBackend _inner;
    private readonly byte[]? _aesKey;
    private readonly byte[]? _hmacKey;
    private readonly string? _passphrase;

    private byte[]? _derivedSalt;
    private byte[]? _derivedAesKey;
    private byte[]? _derivedHmacKey;

    private readonly object _cryptoGate = new();
    private readonly Aes? _aes;
    private readonly IncrementalHash? _hmac;
    private Dictionary<string, byte[]>? _writeScratch;
    private readonly byte[] _ivScratch = new byte[IvSize];
    private bool _disposed;

    public EncryptedSaveBackend(ISaveBackend inner, byte[] key)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (key is null)
            throw new ArgumentNullException(nameof(key));
        if (key.Length == 0)
            throw new ArgumentException("Key must not be empty.", nameof(key));

        (_aesKey, _hmacKey) = DeriveKeys(key);
        (_aes, _hmac) = CreateCryptoPrimitives(_aesKey, _hmacKey);
    }

    public EncryptedSaveBackend(ISaveBackend inner, string passphrase)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (passphrase is null)
            throw new ArgumentNullException(nameof(passphrase));
        if (passphrase.Length == 0)
            throw new ArgumentException("Passphrase must not be empty.", nameof(passphrase));

        _passphrase = passphrase;
    }

    public void Dispose()
    {
        lock (_cryptoGate)
        {
            if (_disposed)
                return;
            _disposed = true;

            _aes?.Dispose();
            _hmac?.Dispose();

            ZeroMemoryIfNotNull(_aesKey);
            ZeroMemoryIfNotNull(_hmacKey);
            ZeroMemoryIfNotNull(_derivedAesKey);
            ZeroMemoryIfNotNull(_derivedHmacKey);
            ZeroMemoryIfNotNull(_derivedSalt);
            _derivedAesKey = null;
            _derivedHmacKey = null;
            _derivedSalt = null;
        }

        (_inner as IDisposable)?.Dispose();
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(EncryptedSaveBackend));
    }

    private static void ZeroMemoryIfNotNull(byte[]? buffer)
    {
        if (buffer is not null)
            CryptographicOperations.ZeroMemory(buffer);
    }

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (bundle is null)
            return null;

        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_passphrase is not null)
                await EnsureDerivedKeysForPayloadAsync(pair.Value, cancellationToken).ConfigureAwait(false);
            documents[pair.Key] = Unprotect(bundle.FormatVersion, pair.Key, pair.Value);
        }

        return new SaveBundle(bundle.FormatVersion, documents);
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        var documents = Interlocked.Exchange(ref _writeScratch, null)
            ?? new Dictionary<string, byte[]>(bundle.Documents.Count);

        byte[]? bundleSalt = null;
        (byte[] AesKey, byte[] HmacKey)? bundleKeys = null;
        if (_passphrase is not null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bundleSalt = new byte[SaltSize];
            RandomNumberGenerator.Fill(bundleSalt);
#if !UNITY_WEBGL || UNITY_EDITOR
            var derived = await Task.Run(() => DeriveKeysFromPassphrase(bundleSalt), cancellationToken)
                .ConfigureAwait(false);
#else
            var derived = DeriveKeysFromPassphrase(bundleSalt);
#endif
            bundleKeys = derived;
            lock (_cryptoGate)
            {
                if (_disposed)
                {
                    ZeroMemoryIfNotNull(derived.AesKey);
                    ZeroMemoryIfNotNull(derived.HmacKey);
                    throw new ObjectDisposedException(nameof(EncryptedSaveBackend));
                }

                _derivedSalt = (byte[])bundleSalt.Clone();
                _derivedAesKey = derived.AesKey;
                _derivedHmacKey = derived.HmacKey;
            }
        }

        foreach (var pair in bundle.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            documents[pair.Key] =
                bundleSalt is not null && bundleKeys is not null
                    ? ProtectCore(
                        bundle.FormatVersion,
                        pair.Key,
                        pair.Value,
                        FormatTagPassphrase,
                        bundleSalt,
                        bundleKeys.Value.AesKey,
                        bundleKeys.Value.HmacKey
                    )
                    : ProtectCore(bundle.FormatVersion, pair.Key, pair.Value, FormatTagKey, null, _aesKey!, _hmacKey!);
        }

        await _inner
            .WriteAsync(new SaveBundle(bundle.FormatVersion, documents), cancellationToken)
            .ConfigureAwait(false);

        documents.Clear();
        Volatile.Write(ref _writeScratch, documents);
    }

    private async ValueTask EnsureDerivedKeysForPayloadAsync(byte[]? payload, CancellationToken cancellationToken)
    {
        if (payload is null || payload.Length < MinPassphrasePayloadSize || payload[0] != FormatTagPassphrase)
            return;

        byte[] saltCopy;
        lock (_cryptoGate)
        {
            ThrowIfDisposed();
            if (_derivedSalt is not null && payload.AsSpan(1, SaltSize).SequenceEqual(_derivedSalt))
                return;
            saltCopy = payload.AsSpan(1, SaltSize).ToArray();
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        var derived = await Task.Run(() => DeriveKeysFromPassphrase(saltCopy), cancellationToken).ConfigureAwait(false);
#else
        var derived = DeriveKeysFromPassphrase(saltCopy);
#endif

        lock (_cryptoGate)
        {
            if (_disposed)
            {
                ZeroMemoryIfNotNull(derived.AesKey);
                ZeroMemoryIfNotNull(derived.HmacKey);
                throw new ObjectDisposedException(nameof(EncryptedSaveBackend));
            }

            _derivedSalt = saltCopy;
            _derivedAesKey = derived.AesKey;
            _derivedHmacKey = derived.HmacKey;
        }
    }

    internal byte[] Protect(int formatVersion, string documentKey, byte[] plaintext)
    {
        if (_passphrase is not null)
        {
            var salt = new byte[SaltSize];
            RandomNumberGenerator.Fill(salt);
            var (aesKey, hmacKey) = DeriveKeysFromPassphrase(salt);
            return ProtectCore(formatVersion, documentKey, plaintext, FormatTagPassphrase, salt, aesKey, hmacKey);
        }

        return ProtectCore(formatVersion, documentKey, plaintext, FormatTagKey, null, _aesKey!, _hmacKey!);
    }

    internal byte[] Unprotect(int formatVersion, string documentKey, byte[] payload)
    {
        ThrowIfDisposed();
        if (payload is null)
            throw new ArgumentNullException(nameof(payload));
        if (payload.Length == 0)
            throw new SaveTamperDetectedException($"Encrypted document '{documentKey}' payload is empty.");

        if (_passphrase is not null)
            return UnprotectPassphrase(formatVersion, documentKey, payload);

        return UnprotectKey(formatVersion, documentKey, payload);
    }

    private byte[] UnprotectKey(int formatVersion, string documentKey, byte[] payload)
    {
        if (payload[0] != FormatTagKey)
            throw new SaveTamperDetectedException(
                $"Encrypted document '{documentKey}' has an unrecognized format tag (0x{payload[0]:X2}) for a key-based backend."
            );
        if (payload.Length < MinKeyPayloadSize)
            throw new SaveTamperDetectedException(
                $"Encrypted document '{documentKey}' payload is too short ({payload.Length} bytes, minimum {MinKeyPayloadSize})."
            );

        var ivAndCiphertextLength = payload.Length - 1 - TagSize;
        var ciphertextOffset = 1 + IvSize;
        var ciphertextLength = ivAndCiphertextLength - IvSize;

        Span<byte> expectedTag = stackalloc byte[TagSize];
        lock (_cryptoGate)
        {
            ThrowIfDisposed();
            ComputeMac(
                FormatTagKey,
                formatVersion,
                documentKey,
                ReadOnlySpan<byte>.Empty,
                payload.AsSpan(1, ivAndCiphertextLength),
                _hmacKey!,
                expectedTag
            );
            if (
                !CryptographicOperations.FixedTimeEquals(
                    payload.AsSpan(1 + ivAndCiphertextLength, TagSize),
                    expectedTag
                )
            )
                throw new SaveTamperDetectedException(
                    $"Encrypted document '{documentKey}' failed integrity verification (HMAC mismatch)."
                );

            payload.AsSpan(1, IvSize).CopyTo(_ivScratch);

            try
            {
                using var decryptor = _aes!.CreateDecryptor(_aesKey!, _ivScratch);
                return decryptor.TransformFinalBlock(payload, ciphertextOffset, ciphertextLength);
            }
            catch (CryptographicException ex)
            {
                throw new SaveTamperDetectedException(
                    $"Encrypted document '{documentKey}' failed to decrypt after passing integrity verification.",
                    ex
                );
            }
        }
    }

    private byte[] UnprotectPassphrase(int formatVersion, string documentKey, byte[] payload)
    {
        if (payload[0] != FormatTagPassphrase)
            throw new SaveTamperDetectedException(
                $"Encrypted document '{documentKey}' has an unrecognized format tag (0x{payload[0]:X2}) for a passphrase-based backend."
            );
        if (payload.Length < MinPassphrasePayloadSize)
            throw new SaveTamperDetectedException(
                $"Encrypted document '{documentKey}' payload is too short ({payload.Length} bytes, minimum {MinPassphrasePayloadSize})."
            );

        var salt = payload.AsSpan(1, SaltSize);
        var ivAndCiphertextLength = payload.Length - 1 - SaltSize - TagSize;
        var ciphertextOffset = 1 + SaltSize + IvSize;
        var ciphertextLength = ivAndCiphertextLength - IvSize;

        Span<byte> expectedTag = stackalloc byte[TagSize];
        lock (_cryptoGate)
        {
            ThrowIfDisposed();
            var (aesKey, hmacKey) = GetDerivedKeys(salt);
            ComputeMac(
                FormatTagPassphrase,
                formatVersion,
                documentKey,
                salt,
                payload.AsSpan(1 + SaltSize, ivAndCiphertextLength),
                hmacKey,
                expectedTag
            );
            if (
                !CryptographicOperations.FixedTimeEquals(
                    payload.AsSpan(1 + SaltSize + ivAndCiphertextLength, TagSize),
                    expectedTag
                )
            )
                throw new SaveTamperDetectedException(
                    $"Encrypted document '{documentKey}' failed integrity verification (HMAC mismatch)."
                );

            payload.AsSpan(1 + SaltSize, IvSize).CopyTo(_ivScratch);

            using var aes = CreateAes(aesKey);
            try
            {
                using var decryptor = aes.CreateDecryptor(aesKey, _ivScratch);
                return decryptor.TransformFinalBlock(payload, ciphertextOffset, ciphertextLength);
            }
            catch (CryptographicException ex)
            {
                throw new SaveTamperDetectedException(
                    $"Encrypted document '{documentKey}' failed to decrypt after passing integrity verification.",
                    ex
                );
            }
        }
    }

    private byte[] ProtectCore(
        int formatVersion,
        string documentKey,
        byte[] plaintext,
        byte formatTag,
        byte[]? salt,
        byte[] aesKey,
        byte[] hmacKey
    )
    {
        if (plaintext is null)
            throw new ArgumentNullException(nameof(plaintext));

        var headerSize = 1 + (salt?.Length ?? 0);
        var ciphertextLength = (plaintext.Length / 16 + 1) * 16;
        var payload = new byte[headerSize + IvSize + ciphertextLength + TagSize];
        payload[0] = formatTag;
        if (salt is not null)
            salt.AsSpan().CopyTo(payload.AsSpan(1, SaltSize));
        RandomNumberGenerator.Fill(payload.AsSpan(headerSize, IvSize));

        var ciphertextOffset = headerSize + IvSize;
        lock (_cryptoGate)
        {
            ThrowIfDisposed();
            payload.AsSpan(headerSize, IvSize).CopyTo(_ivScratch);
            var aes = salt is null ? _aes! : CreateAes(aesKey);
            try
            {
                using (var encryptor = aes.CreateEncryptor(aesKey, _ivScratch))
                {
                    var fullBlockBytes = (plaintext.Length / 16) * 16;
                    var written =
                        fullBlockBytes > 0
                            ? encryptor.TransformBlock(plaintext, 0, fullBlockBytes, payload, ciphertextOffset)
                            : 0;
                    var finalBlock = encryptor.TransformFinalBlock(
                        plaintext,
                        fullBlockBytes,
                        plaintext.Length - fullBlockBytes
                    );
                    finalBlock.CopyTo(payload.AsSpan(ciphertextOffset + written));
                }

                var ivAndCiphertext = payload.AsSpan(headerSize, IvSize + ciphertextLength);
                ComputeMac(
                    formatTag,
                    formatVersion,
                    documentKey,
                    salt is null ? ReadOnlySpan<byte>.Empty : salt,
                    ivAndCiphertext,
                    hmacKey,
                    payload.AsSpan(headerSize + IvSize + ciphertextLength, TagSize)
                );
            }
            finally
            {
                if (salt is not null)
                    aes.Dispose();
            }
        }
        return payload;
    }

    private (byte[] AesKey, byte[] HmacKey) DeriveKeysFromPassphrase(byte[] salt)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(_passphrase!, salt, Pbkdf2Iterations, HashAlgorithmName.SHA256);
        var ikm = pbkdf2.GetBytes(32);
        try
        {
            return DeriveKeys(ikm);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private (byte[] AesKey, byte[] HmacKey) GetDerivedKeys(ReadOnlySpan<byte> salt)
    {
        if (_derivedSalt is not null && salt.SequenceEqual(_derivedSalt))
            return (_derivedAesKey!, _derivedHmacKey!);

        var saltCopy = salt.ToArray();
        var keys = DeriveKeysFromPassphrase(saltCopy);
        _derivedSalt = saltCopy;
        _derivedAesKey = keys.AesKey;
        _derivedHmacKey = keys.HmacKey;
        return keys;
    }

    private static Aes CreateAes(byte[] aesKey)
    {
        var aes = Aes.Create();
        aes.Key = aesKey;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    private static (Aes Aes, IncrementalHash Hmac) CreateCryptoPrimitives(byte[] aesKey, byte[] hmacKey)
    {
        return (CreateAes(aesKey), IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, hmacKey));
    }

    private void ComputeMac(
        byte formatTag,
        int formatVersion,
        string documentKey,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> ivAndCiphertext,
        byte[] hmacKey,
        Span<byte> destination
    )
    {
        if (_hmac is not null && ReferenceEquals(hmacKey, _hmacKey))
        {
            ComputeMacWith(_hmac, formatTag, formatVersion, documentKey, salt, ivAndCiphertext, destination);
            return;
        }

        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, hmacKey);
        ComputeMacWith(hmac, formatTag, formatVersion, documentKey, salt, ivAndCiphertext, destination);
    }

    private static void ComputeMacWith(
        IncrementalHash hmac,
        byte formatTag,
        int formatVersion,
        string documentKey,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> ivAndCiphertext,
        Span<byte> destination
    )
    {
        var maxKeyByteCount = Encoding.UTF8.GetMaxByteCount(documentKey.Length);
        byte[]? rentedKeyBuffer = null;
        try
        {
            Span<byte> keyBuffer =
                maxKeyByteCount <= MaxStackKeyBytes
                    ? stackalloc byte[maxKeyByteCount]
                    : (rentedKeyBuffer = ArrayPool<byte>.Shared.Rent(maxKeyByteCount));
            var keyByteLength = Encoding.UTF8.GetBytes(documentKey, keyBuffer);

            Span<byte> header = stackalloc byte[1 + 4 + 4];
            header[0] = formatTag;
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(1, 4), formatVersion);
            BinaryPrimitives.WriteInt32LittleEndian(header.Slice(5, 4), keyByteLength);

            hmac.AppendData(header);
            hmac.AppendData(keyBuffer.Slice(0, keyByteLength));
            if (!salt.IsEmpty)
                hmac.AppendData(salt);
            hmac.AppendData(ivAndCiphertext);
            if (!hmac.TryGetHashAndReset(destination, out var bytesWritten) || bytesWritten != TagSize)
                throw new CryptographicException("Failed to compute HMAC-SHA256 tag.");
        }
        finally
        {
            if (rentedKeyBuffer is not null)
                ArrayPool<byte>.Shared.Return(rentedKeyBuffer);
        }
    }

    private static (byte[] AesKey, byte[] HmacKey) DeriveKeys(byte[] ikm)
    {
        var prk = Hmac(new byte[32], ikm);
        try
        {
            var aesKey = Hmac(prk, ExpandBlockInput(_aesInfo));
            var hmacKey = Hmac(prk, ExpandBlockInput(_hmacInfo));
            return (aesKey, hmacKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(prk);
        }
    }

    private static byte[] ExpandBlockInput(byte[] info)
    {
        var input = new byte[info.Length + 1];
        info.AsSpan().CopyTo(input);
        input[info.Length] = 0x01;
        return input;
    }

    private static byte[] Hmac(byte[] key, byte[] message)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(message);
    }
}
