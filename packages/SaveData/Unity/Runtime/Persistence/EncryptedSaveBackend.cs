using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

// AesGcm は Unity IL2CPP で PlatformNotSupportedException が起きる環境があるため、
// AES-256-CBC と PKCS7 と Encrypt-then-MAC を組み合わせた方式を採用する。
public sealed class EncryptedSaveBackend : IGenerationBackend, IDisposable, IAsyncDisposable
{
    private const string SealControlKey = "~seal";
    private const byte FormatTagKey = 0x01;
    private const byte FormatTagPassphrase = 0x02;
    private const byte SealVersion = 0x02;
    private const byte DomainGeneration = 0x01;
    private const byte DomainStandalone = 0x02;
    private const byte FlagLegacy = 0x01;
    private const byte FlagSealed = 0x02;
    private const int BundleIdSize = 16;
    private const int SaltSize = 16;
    private const int IvSize = 16;
    private const int MinBlockSize = 16;
    private const int TagSize = 32;
    private const int MinKeyPayloadSize = 1 + IvSize + MinBlockSize + TagSize;
    private const int MinPassphrasePayloadSize = 1 + SaltSize + IvSize + MinBlockSize + TagSize;
    private const int SealFixedHeaderSize = 4 + 1 + 1 + 1 + 1 + 1 + 4 + 8 + BundleIdSize + 1;
    private const int Pbkdf2Iterations = 210_000;
    private const int MaxStackKeyBytes = 256;

    private static readonly byte[] _sealMagic = { (byte)'S', (byte)'E', (byte)'A', (byte)'L' };
    private static readonly byte[] _aesInfo = Encoding.UTF8.GetBytes("UnityKits.SaveData.v1.AES");
    private static readonly byte[] _hmacInfo = Encoding.UTF8.GetBytes("UnityKits.SaveData.v1.HMAC");
    private static readonly byte[] _sealInfo = Encoding.UTF8.GetBytes("UnityKits.SaveData.v2.SEAL");
    private static readonly byte[] _docV2Domain = Encoding.UTF8.GetBytes("UnityKits.SaveData.v2.DOC");
    private static readonly UTF8Encoding _strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private readonly ISaveBackend _inner;
    private readonly byte[]? _aesKey;
    private readonly byte[]? _hmacKey;
    private readonly byte[]? _sealKey;
    private readonly string? _passphrase;

    private readonly object _lifecycleGate = new();
    private int _activeOperations;
    private bool _disposeRequested;
    private bool _cleanupCompleted;
    private TaskCompletionSource<bool>? _drainTcs;

    public EncryptedSaveBackend(ISaveBackend inner, byte[] key)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (key is null)
            throw new ArgumentNullException(nameof(key));
        if (key.Length == 0)
            throw new ArgumentException("Key must not be empty.", nameof(key));

        (_aesKey, _hmacKey, _sealKey) = DeriveKeys(key);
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
        var shouldCleanup = false;
        TaskCompletionSource<bool>? drainTcs = null;

        lock (_lifecycleGate)
        {
            _disposeRequested = true;
            if (!_cleanupCompleted && _activeOperations == 0)
            {
                _cleanupCompleted = true;
                shouldCleanup = true;
                drainTcs = _drainTcs;
            }
        }

        if (shouldCleanup)
        {
            try
            {
                CleanupResourcesSync();
            }
            finally
            {
                drainTcs?.TrySetResult(true);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool>? drainTcs = null;

        lock (_lifecycleGate)
        {
            _disposeRequested = true;
            if (!_cleanupCompleted && _activeOperations == 0)
            {
                _cleanupCompleted = true;
                shouldCleanup = true;
                drainTcs = _drainTcs ??= new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
            }
            else if (!_cleanupCompleted || (_drainTcs is not null && !_drainTcs.Task.IsCompleted))
            {
                drainTcs = _drainTcs ??= new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
            }
        }

        if (shouldCleanup)
        {
            try
            {
                await CleanupResourcesAsync().ConfigureAwait(false);
            }
            finally
            {
                drainTcs?.TrySetResult(true);
            }
            return;
        }

        if (drainTcs is not null)
            await drainTcs.Task.ConfigureAwait(false);
    }

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        EnterOperation();
        try
        {
            if (_inner is IGenerationBackend generationInner)
            {
                return await generationInner
                    .ReadVerifiedAsync(
                        (stamp, rawBundle) =>
                            VerifyAndUnprotectBundle(stamp, DomainGeneration, rawBundle, cachedKeys: null),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bundle is null)
                return null;

            var standaloneStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: true);
            return VerifyAndUnprotectBundle(standaloneStamp, DomainStandalone, bundle, cachedKeys: null);
        }
        finally
        {
            await ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        EnterOperation();
        try
        {
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (_inner is IGenerationBackend generationInner)
            {
                return await generationInner
                    .ReadVerifiedAsync(
                        (stamp, rawBundle) =>
                        {
                            var decrypted = VerifyAndUnprotectBundle(
                                stamp,
                                DomainGeneration,
                                rawBundle,
                                cachedKeys: null
                            );
                            var verified = verify(stamp, decrypted);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bundle is null)
                return null;

            var standaloneStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: true);
            var decryptedStandalone = VerifyAndUnprotectBundle(
                standaloneStamp,
                DomainStandalone,
                bundle,
                cachedKeys: null
            );
            var verifiedStandalone = verify(standaloneStamp, decryptedStandalone);
            if (verifiedStandalone is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return verifiedStandalone;
        }
        finally
        {
            await ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        EnterOperation();
        try
        {
            if (bundle is null)
                throw new ArgumentNullException(nameof(bundle));

            await WriteCoreAsync(_ => bundle, verify: null, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        EnterOperation();
        try
        {
            if (!seal)
                throw new ArgumentException("EncryptedSaveBackend requires sealed writes.", nameof(seal));
            if (prepare is null)
                throw new ArgumentNullException(nameof(prepare));
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            await WriteCoreAsync(prepare, verify, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await ExitOperationAsync().ConfigureAwait(false);
        }
    }

    private async ValueTask WriteCoreAsync(
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        OperationKeys? passphraseKeys = null;
        var bundleId = new byte[BundleIdSize];
        RandomNumberGenerator.Fill(bundleId);

        try
        {
            byte[] aesKey;
            byte[] hmacKey;
            byte[] sealKey;
            byte[]? salt;

            if (_passphrase is not null)
            {
                var bundleSalt = new byte[SaltSize];
                RandomNumberGenerator.Fill(bundleSalt);
#if !UNITY_WEBGL || UNITY_EDITOR
                var derived = await Task.Run(() => DeriveKeysFromPassphrase(bundleSalt), cancellationToken)
                    .ConfigureAwait(false);
#else
                var derived = DeriveKeysFromPassphrase(bundleSalt);
#endif
                passphraseKeys = new OperationKeys(bundleSalt, derived.AesKey, derived.HmacKey, derived.SealKey);
                salt = bundleSalt;
                aesKey = derived.AesKey;
                hmacKey = derived.HmacKey;
                sealKey = derived.SealKey;
            }
            else
            {
                salt = null;
                aesKey = _aesKey!;
                hmacKey = _hmacKey!;
                sealKey = _sealKey!;
            }

            if (_inner is IGenerationBackend generationInner)
            {
                await generationInner
                    .WritePreparedAsync(
                        seal: true,
                        stamp =>
                        {
                            var plaintextBundle = prepare(stamp);
                            if (plaintextBundle is null)
                                throw new InvalidOperationException("Prepare callback returned null.");
                            return PrepareSealedBundle(
                                stamp,
                                DomainGeneration,
                                plaintextBundle,
                                bundleId,
                                salt,
                                aesKey,
                                hmacKey,
                                sealKey,
                                cancellationToken
                            );
                        },
                        (stamp, writtenBundle) =>
                        {
                            var decrypted = VerifyAndUnprotectBundle(
                                stamp,
                                DomainGeneration,
                                writtenBundle,
                                passphraseKeys
                            );
                            if (verify is null)
                                return decrypted;

                            var verified = verify(stamp, decrypted);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            var standaloneStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: true);
            var plaintextStandalone = prepare(standaloneStamp);
            if (plaintextStandalone is null)
                throw new InvalidOperationException("Prepare callback returned null.");

            var sealedBundle = PrepareSealedBundle(
                standaloneStamp,
                DomainStandalone,
                plaintextStandalone,
                bundleId,
                salt,
                aesKey,
                hmacKey,
                sealKey,
                cancellationToken
            );
            await _inner.WriteAsync(sealedBundle, cancellationToken).ConfigureAwait(false);

            var decryptedStandalone = VerifyAndUnprotectBundle(
                standaloneStamp,
                DomainStandalone,
                sealedBundle,
                passphraseKeys
            );
            if (verify is not null)
            {
                var verifiedStandalone = verify(standaloneStamp, decryptedStandalone);
                if (verifiedStandalone is null)
                    throw new InvalidOperationException("Verify callback returned null.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bundleId);
            passphraseKeys?.Dispose();
        }
    }

    private void EnterOperation()
    {
        lock (_lifecycleGate)
        {
            if (_disposeRequested)
                throw new ObjectDisposedException(nameof(EncryptedSaveBackend));
            _activeOperations++;
        }
    }

    private void ExitOperationSync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool>? drainTcs = null;

        lock (_lifecycleGate)
        {
            _activeOperations--;
            if (_activeOperations == 0 && _disposeRequested && !_cleanupCompleted)
            {
                _cleanupCompleted = true;
                shouldCleanup = true;
                drainTcs = _drainTcs;
            }
        }

        if (shouldCleanup)
        {
            try
            {
                CleanupResourcesSync();
            }
            finally
            {
                drainTcs?.TrySetResult(true);
            }
        }
    }

    private async ValueTask ExitOperationAsync()
    {
        var shouldCleanup = false;
        TaskCompletionSource<bool>? drainTcs = null;

        lock (_lifecycleGate)
        {
            _activeOperations--;
            if (_activeOperations == 0 && _disposeRequested && !_cleanupCompleted)
            {
                _cleanupCompleted = true;
                shouldCleanup = true;
                drainTcs = _drainTcs;
            }
        }

        if (shouldCleanup)
        {
            try
            {
                await CleanupResourcesAsync().ConfigureAwait(false);
            }
            finally
            {
                drainTcs?.TrySetResult(true);
            }
        }
    }

    private void ZeroMasterKeys()
    {
        ZeroMemoryIfNotNull(_aesKey);
        ZeroMemoryIfNotNull(_hmacKey);
        ZeroMemoryIfNotNull(_sealKey);
    }

    private void CleanupResourcesSync()
    {
        ZeroMasterKeys();
        (_inner as IDisposable)?.Dispose();
    }

    private async ValueTask CleanupResourcesAsync()
    {
        ZeroMasterKeys();
        if (_inner is IAsyncDisposable asyncInner)
        {
            await asyncInner.DisposeAsync().ConfigureAwait(false);
            return;
        }

        (_inner as IDisposable)?.Dispose();
    }

    private static void ZeroMemoryIfNotNull(byte[]? buffer)
    {
        if (buffer is not null)
            CryptographicOperations.ZeroMemory(buffer);
    }

    internal static string EncodeStorageKey(string logicalKey)
    {
        if (string.IsNullOrEmpty(logicalKey))
            throw new ArgumentException("Document key must be non-empty.", nameof(logicalKey));

        return logicalKey[0] == '~' ? "~" + logicalKey : logicalKey;
    }

    internal static string DecodeStorageKey(string storageKey)
    {
        if (string.IsNullOrEmpty(storageKey))
            throw new SaveTamperDetectedException("Encrypted save bundle contains an empty storage key.");

        if (storageKey[0] != '~')
            return storageKey;

        if (storageKey.Length < 2 || storageKey[1] != '~')
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted save bundle contains a non-canonical control-prefixed key '{0}'.",
                    storageKey
                )
            );

        return storageKey.Substring(1);
    }

    internal byte[] Protect(int formatVersion, string documentKey, byte[] plaintext)
    {
        EnterOperation();
        try
        {
            if (_passphrase is not null)
            {
                var salt = new byte[SaltSize];
                RandomNumberGenerator.Fill(salt);
                var (aesKey, hmacKey, sealKey) = DeriveKeysFromPassphrase(salt);
                try
                {
                    using var aes = CreateAes(aesKey);
                    return ProtectDocumentCore(
                        aes,
                        formatVersion,
                        documentKey,
                        plaintext,
                        FormatTagPassphrase,
                        bundleId: ReadOnlySpan<byte>.Empty,
                        salt,
                        aesKey,
                        hmacKey,
                        isV2: false
                    );
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(aesKey);
                    CryptographicOperations.ZeroMemory(hmacKey);
                    CryptographicOperations.ZeroMemory(sealKey);
                }
            }

            using (var aes = CreateAes(_aesKey!))
            {
                return ProtectDocumentCore(
                    aes,
                    formatVersion,
                    documentKey,
                    plaintext,
                    FormatTagKey,
                    bundleId: ReadOnlySpan<byte>.Empty,
                    salt: null,
                    _aesKey!,
                    _hmacKey!,
                    isV2: false
                );
            }
        }
        finally
        {
            ExitOperationSync();
        }
    }

    internal byte[] Unprotect(int formatVersion, string documentKey, byte[] payload)
    {
        EnterOperation();
        try
        {
            if (payload is null)
                throw new ArgumentNullException(nameof(payload));
            if (payload.Length == 0)
                throw new SaveTamperDetectedException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Encrypted document '{0}' payload is empty.",
                        documentKey
                    )
                );

            if (_passphrase is not null)
                return UnprotectLegacyPassphrase(formatVersion, documentKey, payload);

            return UnprotectLegacyKey(formatVersion, documentKey, payload);
        }
        finally
        {
            ExitOperationSync();
        }
    }

    private SaveBundle PrepareSealedBundle(
        SaveStamp stamp,
        byte domain,
        SaveBundle plaintextBundle,
        byte[] bundleId,
        byte[]? salt,
        byte[] aesKey,
        byte[] hmacKey,
        byte[] sealKey,
        CancellationToken cancellationToken
    )
    {
        var mode = salt is not null ? FormatTagPassphrase : FormatTagKey;
        var count = plaintextBundle.Documents.Count;
        var logicalKeys = count == 0 ? Array.Empty<string>() : new string[count];
        var index = 0;
        foreach (var pair in plaintextBundle.Documents)
            logicalKeys[index++] = pair.Key;

        if (count > 1)
            Array.Sort(logicalKeys, StringComparer.Ordinal);

        var storedDocuments = new Dictionary<string, byte[]>(count + 1, StringComparer.Ordinal);
        var ciphertexts = count == 0 ? Array.Empty<byte[]>() : new byte[count][];

        if (count > 0)
        {
            using var aes = CreateAes(aesKey);
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var logicalKey = logicalKeys[i];
                var plaintext = plaintextBundle.Documents[logicalKey];
                var ciphertext = ProtectDocumentCore(
                    aes,
                    plaintextBundle.FormatVersion,
                    logicalKey,
                    plaintext,
                    mode,
                    bundleId,
                    salt,
                    aesKey,
                    hmacKey,
                    isV2: true
                );
                storedDocuments[EncodeStorageKey(logicalKey)] = ciphertext;
                ciphertexts[i] = ciphertext;
            }
        }

        Span<byte> collectionTag = stackalloc byte[TagSize];
        try
        {
            ComputeCollectionTag(
                mode,
                domain,
                stamp,
                bundleId,
                salt is null ? ReadOnlySpan<byte>.Empty : salt,
                plaintextBundle.FormatVersion,
                logicalKeys,
                ciphertexts,
                sealKey,
                collectionTag
            );

            storedDocuments[SealControlKey] = BuildSealRecord(
                mode,
                domain,
                stamp,
                bundleId,
                salt is null ? ReadOnlySpan<byte>.Empty : salt,
                collectionTag
            );
        }
        finally
        {
            CryptographicOperations.ZeroMemory(collectionTag);
        }

        return new SaveBundle(plaintextBundle.FormatVersion, storedDocuments);
    }

    private SaveBundle VerifyAndUnprotectBundle(
        SaveStamp stamp,
        byte expectedDomain,
        SaveBundle storedBundle,
        OperationKeys? cachedKeys
    )
    {
        if (stamp.Legacy)
            return UnprotectLegacyBundle(storedBundle);

        if (!stamp.Sealed)
            throw new SaveTamperDetectedException("Encrypted save bundle is missing the physical sealed flag.");

        if (!storedBundle.Documents.TryGetValue(SealControlKey, out var sealBytes) || sealBytes is null)
            throw new SaveTamperDetectedException("Encrypted save bundle is missing the required '~seal' record.");

        var expectedMode = _passphrase is not null ? FormatTagPassphrase : FormatTagKey;
        var seal = ParseSealRecord(sealBytes);

        if (seal.Mode != expectedMode)
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted save bundle mode mismatch: expected 0x{0:X2}, found 0x{1:X2}.",
                    expectedMode,
                    seal.Mode
                )
            );

        if (seal.Domain != expectedDomain)
            throw new SaveTamperDetectedException("Encrypted save bundle domain does not match the storage backend.");

        if (seal.Legacy != stamp.Legacy || seal.Sealed != stamp.Sealed)
            throw new SaveTamperDetectedException(
                "Encrypted save bundle physical protection flags do not match the seal record."
            );

        var expectedHasSlot = stamp.Slot.HasValue;
        var expectedSlot = stamp.Slot ?? 0;
        if (seal.HasSlot != expectedHasSlot || seal.Slot != expectedSlot || seal.Generation != stamp.Generation)
            throw new SaveTamperDetectedException(
                "Encrypted save bundle slot or generation does not match the seal record."
            );

        var userCount = storedBundle.Documents.Count - 1;
        var logicalKeys = userCount == 0 ? Array.Empty<string>() : new string[userCount];
        var storedByLogical = new Dictionary<string, byte[]>(userCount, StringComparer.Ordinal);
        var idx = 0;

        foreach (var pair in storedBundle.Documents)
        {
            if (string.Equals(pair.Key, SealControlKey, StringComparison.Ordinal))
                continue;
            if (pair.Value is null)
                throw new SaveTamperDetectedException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Encrypted document '{0}' has a null payload.",
                        pair.Key
                    )
                );

            var logicalKey = DecodeStorageKey(pair.Key);
            if (storedByLogical.ContainsKey(logicalKey))
                throw new SaveTamperDetectedException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Encrypted save bundle contains duplicate logical key '{0}'.",
                        logicalKey
                    )
                );

            storedByLogical[logicalKey] = pair.Value;
            logicalKeys[idx++] = logicalKey;
        }

        if (userCount > 1)
            Array.Sort(logicalKeys, StringComparer.Ordinal);

        var ciphertexts = userCount == 0 ? Array.Empty<byte[]>() : new byte[userCount][];
        for (var i = 0; i < userCount; i++)
            ciphertexts[i] = storedByLogical[logicalKeys[i]];

        OperationKeys? transientKeys = null;
        byte[] aesKey;
        byte[] hmacKey;
        byte[] sealKey;

        try
        {
            if (_passphrase is not null)
            {
                if (cachedKeys is not null && seal.Salt.AsSpan().SequenceEqual(cachedKeys.Salt))
                {
                    aesKey = cachedKeys.AesKey;
                    hmacKey = cachedKeys.HmacKey;
                    sealKey = cachedKeys.SealKey;
                }
                else
                {
                    var derived = DeriveKeysFromPassphrase(seal.Salt);
                    transientKeys = new OperationKeys(seal.Salt, derived.AesKey, derived.HmacKey, derived.SealKey);
                    aesKey = derived.AesKey;
                    hmacKey = derived.HmacKey;
                    sealKey = derived.SealKey;
                }
            }
            else
            {
                aesKey = _aesKey!;
                hmacKey = _hmacKey!;
                sealKey = _sealKey!;
            }

            Span<byte> expectedCollectionTag = stackalloc byte[TagSize];
            try
            {
                ComputeCollectionTag(
                    expectedMode,
                    expectedDomain,
                    stamp,
                    seal.BundleId,
                    seal.Salt,
                    storedBundle.FormatVersion,
                    logicalKeys,
                    ciphertexts,
                    sealKey,
                    expectedCollectionTag
                );

                if (!CryptographicOperations.FixedTimeEquals(seal.CollectionTag, expectedCollectionTag))
                    throw new SaveTamperDetectedException(
                        "Encrypted save bundle failed collection integrity verification."
                    );
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expectedCollectionTag);
            }

            Span<byte> expectedDocTag = stackalloc byte[TagSize];
            try
            {
                for (var i = 0; i < userCount; i++)
                {
                    VerifyV2DocumentMac(
                        expectedMode,
                        storedBundle.FormatVersion,
                        logicalKeys[i],
                        seal.BundleId,
                        seal.Salt,
                        ciphertexts[i],
                        hmacKey,
                        expectedDocTag
                    );
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expectedDocTag);
            }

            var documents = new Dictionary<string, byte[]>(userCount, StringComparer.Ordinal);
            if (userCount > 0)
            {
                using var aes = CreateAes(aesKey);
                var iv = new byte[IvSize];
                try
                {
                    for (var i = 0; i < userCount; i++)
                    {
                        documents[logicalKeys[i]] = DecryptVerifiedPayload(
                            aes,
                            aesKey,
                            iv,
                            expectedMode,
                            logicalKeys[i],
                            ciphertexts[i]
                        );
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(iv);
                }
            }

            return new SaveBundle(storedBundle.FormatVersion, documents);
        }
        finally
        {
            transientKeys?.Dispose();
        }
    }

    private SaveBundle UnprotectLegacyBundle(SaveBundle storedBundle)
    {
        var count = storedBundle.Documents.Count;
        var keys = count == 0 ? Array.Empty<string>() : new string[count];
        var payloads = count == 0 ? Array.Empty<byte[]>() : new byte[count][];
        var idx = 0;
        foreach (var pair in storedBundle.Documents)
        {
            if (pair.Value is null || pair.Value.Length == 0)
                throw new SaveTamperDetectedException(
                    string.Format(CultureInfo.InvariantCulture, "Encrypted document '{0}' payload is empty.", pair.Key)
                );
            keys[idx] = pair.Key;
            payloads[idx] = pair.Value;
            idx++;
        }

        if (_passphrase is null)
        {
            Span<byte> expectedTag = stackalloc byte[TagSize];
            try
            {
                for (var i = 0; i < count; i++)
                    VerifyLegacyKeyMac(storedBundle.FormatVersion, keys[i], payloads[i], _hmacKey!, expectedTag);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expectedTag);
            }

            var documents = new Dictionary<string, byte[]>(count, StringComparer.Ordinal);
            if (count > 0)
            {
                using var aes = CreateAes(_aesKey!);
                var iv = new byte[IvSize];
                try
                {
                    for (var i = 0; i < count; i++)
                        documents[keys[i]] = DecryptVerifiedPayload(
                            aes,
                            _aesKey!,
                            iv,
                            FormatTagKey,
                            keys[i],
                            payloads[i]
                        );
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(iv);
                }
            }

            return new SaveBundle(storedBundle.FormatVersion, documents);
        }

        var derivedList = new List<OperationKeys>();
        try
        {
            var docKeys = count == 0 ? Array.Empty<OperationKeys>() : new OperationKeys[count];
            Span<byte> expectedTag = stackalloc byte[TagSize];
            try
            {
                for (var i = 0; i < count; i++)
                {
                    var payload = payloads[i];
                    ValidatePayloadHeader(FormatTagPassphrase, keys[i], payload);
                    var saltSpan = payload.AsSpan(1, SaltSize);
                    OperationKeys? matched = null;
                    for (var j = 0; j < derivedList.Count; j++)
                    {
                        if (saltSpan.SequenceEqual(derivedList[j].Salt))
                        {
                            matched = derivedList[j];
                            break;
                        }
                    }

                    if (matched is null)
                    {
                        var saltCopy = saltSpan.ToArray();
                        var derived = DeriveKeysFromPassphrase(saltCopy);
                        matched = new OperationKeys(saltCopy, derived.AesKey, derived.HmacKey, derived.SealKey);
                        derivedList.Add(matched);
                    }

                    var ivAndCiphertextLength = payload.Length - 1 - SaltSize - TagSize;
                    ComputeLegacyMac(
                        FormatTagPassphrase,
                        storedBundle.FormatVersion,
                        keys[i],
                        saltSpan,
                        payload.AsSpan(1 + SaltSize, ivAndCiphertextLength),
                        matched.HmacKey,
                        expectedTag
                    );
                    if (
                        !CryptographicOperations.FixedTimeEquals(
                            payload.AsSpan(1 + SaltSize + ivAndCiphertextLength, TagSize),
                            expectedTag
                        )
                    )
                    {
                        throw new SaveTamperDetectedException(
                            string.Format(
                                CultureInfo.InvariantCulture,
                                "Encrypted document '{0}' failed integrity verification.",
                                keys[i]
                            )
                        );
                    }

                    docKeys[i] = matched;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expectedTag);
            }

            var documents = new Dictionary<string, byte[]>(count, StringComparer.Ordinal);
            var iv = new byte[IvSize];
            try
            {
                for (var i = 0; i < count; i++)
                {
                    using var aes = CreateAes(docKeys[i].AesKey);
                    documents[keys[i]] = DecryptVerifiedPayload(
                        aes,
                        docKeys[i].AesKey,
                        iv,
                        FormatTagPassphrase,
                        keys[i],
                        payloads[i]
                    );
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(iv);
            }

            return new SaveBundle(storedBundle.FormatVersion, documents);
        }
        finally
        {
            for (var i = 0; i < derivedList.Count; i++)
                derivedList[i].Dispose();
        }
    }

    private byte[] UnprotectLegacyKey(int formatVersion, string documentKey, byte[] payload)
    {
        Span<byte> expectedTag = stackalloc byte[TagSize];
        try
        {
            VerifyLegacyKeyMac(formatVersion, documentKey, payload, _hmacKey!, expectedTag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expectedTag);
        }

        using var aes = CreateAes(_aesKey!);
        var iv = new byte[IvSize];
        try
        {
            return DecryptVerifiedPayload(aes, _aesKey!, iv, FormatTagKey, documentKey, payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(iv);
        }
    }

    private byte[] UnprotectLegacyPassphrase(int formatVersion, string documentKey, byte[] payload)
    {
        ValidatePayloadHeader(FormatTagPassphrase, documentKey, payload);
        var salt = payload.AsSpan(1, SaltSize).ToArray();
        var (aesKey, hmacKey, sealKey) = DeriveKeysFromPassphrase(salt);
        var iv = new byte[IvSize];
        Span<byte> expectedTag = stackalloc byte[TagSize];

        try
        {
            var ivAndCiphertextLength = payload.Length - 1 - SaltSize - TagSize;
            ComputeLegacyMac(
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
            {
                throw new SaveTamperDetectedException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Encrypted document '{0}' failed integrity verification.",
                        documentKey
                    )
                );
            }

            using var aes = CreateAes(aesKey);
            return DecryptVerifiedPayload(aes, aesKey, iv, FormatTagPassphrase, documentKey, payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(expectedTag);
            CryptographicOperations.ZeroMemory(iv);
            CryptographicOperations.ZeroMemory(aesKey);
            CryptographicOperations.ZeroMemory(hmacKey);
            CryptographicOperations.ZeroMemory(sealKey);
        }
    }

    private static void ValidatePayloadHeader(byte expectedMode, string documentKey, byte[] payload)
    {
        if (payload.Length == 0 || payload[0] != expectedMode)
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted document '{0}' has an unrecognized format tag.",
                    documentKey
                )
            );

        var minSize = expectedMode == FormatTagPassphrase ? MinPassphrasePayloadSize : MinKeyPayloadSize;
        if (payload.Length < minSize)
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted document '{0}' payload is too short.",
                    documentKey
                )
            );
    }

    private static void VerifyLegacyKeyMac(
        int formatVersion,
        string documentKey,
        byte[] payload,
        byte[] hmacKey,
        Span<byte> expectedTag
    )
    {
        ValidatePayloadHeader(FormatTagKey, documentKey, payload);
        var ivAndCiphertextLength = payload.Length - 1 - TagSize;
        ComputeLegacyMac(
            FormatTagKey,
            formatVersion,
            documentKey,
            ReadOnlySpan<byte>.Empty,
            payload.AsSpan(1, ivAndCiphertextLength),
            hmacKey,
            expectedTag
        );
        if (!CryptographicOperations.FixedTimeEquals(payload.AsSpan(1 + ivAndCiphertextLength, TagSize), expectedTag))
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted document '{0}' failed integrity verification.",
                    documentKey
                )
            );
    }

    private static void VerifyV2DocumentMac(
        byte expectedMode,
        int formatVersion,
        string logicalKey,
        ReadOnlySpan<byte> bundleId,
        ReadOnlySpan<byte> expectedSalt,
        byte[] payload,
        byte[] hmacKey,
        Span<byte> expectedTag
    )
    {
        ValidatePayloadHeader(expectedMode, logicalKey, payload);

        var headerSize = 1;
        ReadOnlySpan<byte> payloadSalt = ReadOnlySpan<byte>.Empty;
        if (expectedMode == FormatTagPassphrase)
        {
            payloadSalt = payload.AsSpan(1, SaltSize);
            if (!CryptographicOperations.FixedTimeEquals(payloadSalt, expectedSalt))
                throw new SaveTamperDetectedException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Encrypted document '{0}' salt does not match the bundle seal.",
                        logicalKey
                    )
                );
            headerSize += SaltSize;
        }

        var ivAndCiphertextLength = payload.Length - headerSize - TagSize;
        ComputeV2DocumentMac(
            expectedMode,
            bundleId,
            formatVersion,
            logicalKey,
            payloadSalt,
            payload.AsSpan(headerSize, ivAndCiphertextLength),
            hmacKey,
            expectedTag
        );
        if (
            !CryptographicOperations.FixedTimeEquals(
                payload.AsSpan(headerSize + ivAndCiphertextLength, TagSize),
                expectedTag
            )
        )
        {
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted document '{0}' failed document integrity verification.",
                    logicalKey
                )
            );
        }
    }

    private static byte[] DecryptVerifiedPayload(
        Aes aes,
        byte[] aesKey,
        byte[] ivBuffer,
        byte mode,
        string documentKey,
        byte[] payload
    )
    {
        var headerSize = mode == FormatTagPassphrase ? 1 + SaltSize : 1;
        var ciphertextOffset = headerSize + IvSize;
        var ciphertextLength = payload.Length - ciphertextOffset - TagSize;
        payload.AsSpan(headerSize, IvSize).CopyTo(ivBuffer);

        try
        {
            using var decryptor = aes.CreateDecryptor(aesKey, ivBuffer);
            return decryptor.TransformFinalBlock(payload, ciphertextOffset, ciphertextLength);
        }
        catch (CryptographicException ex)
        {
            throw new SaveTamperDetectedException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Encrypted document '{0}' failed to decrypt after passing integrity verification.",
                    documentKey
                ),
                ex
            );
        }
    }

    private static byte[] ProtectDocumentCore(
        Aes aes,
        int formatVersion,
        string logicalKey,
        byte[] plaintext,
        byte formatTag,
        ReadOnlySpan<byte> bundleId,
        byte[]? salt,
        byte[] aesKey,
        byte[] hmacKey,
        bool isV2
    )
    {
        if (plaintext is null)
            throw new ArgumentNullException(nameof(plaintext));

        var headerSize = 1 + (salt?.Length ?? 0);
        var ciphertextLength = ((plaintext.Length / 16) + 1) * 16;
        var payload = new byte[headerSize + IvSize + ciphertextLength + TagSize];
        payload[0] = formatTag;
        if (salt is not null)
            salt.AsSpan().CopyTo(payload.AsSpan(1, SaltSize));
        RandomNumberGenerator.Fill(payload.AsSpan(headerSize, IvSize));

        var iv = new byte[IvSize];
        try
        {
            payload.AsSpan(headerSize, IvSize).CopyTo(iv);
            var ciphertextOffset = headerSize + IvSize;
            using (var encryptor = aes.CreateEncryptor(aesKey, iv))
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
            var tagSpan = payload.AsSpan(headerSize + IvSize + ciphertextLength, TagSize);
            var saltSpan = salt is null ? ReadOnlySpan<byte>.Empty : salt;

            if (isV2)
            {
                ComputeV2DocumentMac(
                    formatTag,
                    bundleId,
                    formatVersion,
                    logicalKey,
                    saltSpan,
                    ivAndCiphertext,
                    hmacKey,
                    tagSpan
                );
            }
            else
            {
                ComputeLegacyMac(formatTag, formatVersion, logicalKey, saltSpan, ivAndCiphertext, hmacKey, tagSpan);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(iv);
        }

        return payload;
    }

    private static byte[] BuildSealRecord(
        byte mode,
        byte domain,
        SaveStamp stamp,
        ReadOnlySpan<byte> bundleId,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> collectionTag
    )
    {
        var totalSize = SealFixedHeaderSize + salt.Length + TagSize;
        var record = new byte[totalSize];
        var span = record.AsSpan();
        var offset = 0;

        _sealMagic.AsSpan().CopyTo(span.Slice(offset, 4));
        offset += 4;
        span[offset++] = SealVersion;
        span[offset++] = mode;
        span[offset++] = domain;
        span[offset++] = EncodeStampFlags(stamp);
        span[offset++] = stamp.Slot.HasValue ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, 4), stamp.Slot ?? 0);
        offset += 4;
        BinaryPrimitives.WriteInt64LittleEndian(span.Slice(offset, 8), stamp.Generation);
        offset += 8;
        bundleId.CopyTo(span.Slice(offset, BundleIdSize));
        offset += BundleIdSize;
        span[offset++] = (byte)salt.Length;
        if (!salt.IsEmpty)
        {
            salt.CopyTo(span.Slice(offset, salt.Length));
            offset += salt.Length;
        }

        collectionTag.CopyTo(span.Slice(offset, TagSize));
        return record;
    }

    private static SealRecord ParseSealRecord(byte[] data)
    {
        if (data.Length < SealFixedHeaderSize + TagSize)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' record is truncated.");

        var span = data.AsSpan();
        var offset = 0;

        if (!span.Slice(offset, 4).SequenceEqual(_sealMagic))
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' magic is invalid.");
        offset += 4;

        var version = span[offset++];
        if (version != SealVersion)
            throw new SaveTamperDetectedException(
                string.Format(CultureInfo.InvariantCulture, "Unsupported '~seal' version 0x{0:X2}.", version)
            );

        var mode = span[offset++];
        if (mode != FormatTagKey && mode != FormatTagPassphrase)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' mode is invalid.");

        var domain = span[offset++];
        if (domain != DomainGeneration && domain != DomainStandalone)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' domain is invalid.");

        var flags = span[offset++];
        if ((flags & ~(FlagLegacy | FlagSealed)) != 0)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' flags are invalid.");
        var legacy = (flags & FlagLegacy) != 0;
        var isSealed = (flags & FlagSealed) != 0;

        var hasSlotByte = span[offset++];
        if (hasSlotByte != 0 && hasSlotByte != 1)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' slot presence flag is invalid.");
        var hasSlot = hasSlotByte == 1;

        var slot = BinaryPrimitives.ReadInt32LittleEndian(span.Slice(offset, 4));
        offset += 4;
        if (!hasSlot && slot != 0)
            throw new SaveTamperDetectedException(
                "Encrypted save bundle '~seal' carries a non-zero slot without slot flag."
            );

        var generation = BinaryPrimitives.ReadInt64LittleEndian(span.Slice(offset, 8));
        offset += 8;

        var bundleId = span.Slice(offset, BundleIdSize).ToArray();
        offset += BundleIdSize;

        var saltLength = span[offset++];
        var expectedSaltLength = mode == FormatTagPassphrase ? SaltSize : 0;
        if (saltLength != expectedSaltLength)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' salt length is invalid.");

        var expectedTotalLength = SealFixedHeaderSize + saltLength + TagSize;
        if (data.Length != expectedTotalLength)
            throw new SaveTamperDetectedException("Encrypted save bundle '~seal' record length is invalid.");

        var salt = saltLength == 0 ? Array.Empty<byte>() : span.Slice(offset, saltLength).ToArray();
        offset += saltLength;

        var collectionTag = span.Slice(offset, TagSize).ToArray();
        return new SealRecord(mode, domain, legacy, isSealed, hasSlot, slot, generation, bundleId, salt, collectionTag);
    }

    private static byte EncodeStampFlags(SaveStamp stamp)
    {
        byte flags = 0;
        if (stamp.Legacy)
            flags |= FlagLegacy;
        if (stamp.Sealed)
            flags |= FlagSealed;
        return flags;
    }

    private static void ComputeCollectionTag(
        byte mode,
        byte domain,
        SaveStamp stamp,
        ReadOnlySpan<byte> bundleId,
        ReadOnlySpan<byte> salt,
        int formatVersion,
        string[] sortedLogicalKeys,
        byte[][] sortedCiphertexts,
        byte[] sealKey,
        Span<byte> destination
    )
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, sealKey);
        hmac.AppendData(_sealInfo);

        Span<byte> fixedHeader = stackalloc byte[1 + 1 + 1 + 1 + 4 + 8 + 1 + 4];
        var offset = 0;
        fixedHeader[offset++] = SealVersion;
        fixedHeader[offset++] = mode;
        fixedHeader[offset++] = domain;
        fixedHeader[offset++] = stamp.Slot.HasValue ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32LittleEndian(fixedHeader.Slice(offset, 4), stamp.Slot ?? 0);
        offset += 4;
        BinaryPrimitives.WriteInt64LittleEndian(fixedHeader.Slice(offset, 8), stamp.Generation);
        offset += 8;
        fixedHeader[offset++] = EncodeStampFlags(stamp);
        BinaryPrimitives.WriteInt32LittleEndian(fixedHeader.Slice(offset, 4), bundleId.Length);
        hmac.AppendData(fixedHeader);
        hmac.AppendData(bundleId);

        Span<byte> intBuf = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(intBuf, salt.Length);
        hmac.AppendData(intBuf);
        if (!salt.IsEmpty)
            hmac.AppendData(salt);

        BinaryPrimitives.WriteInt32LittleEndian(intBuf, formatVersion);
        hmac.AppendData(intBuf);

        BinaryPrimitives.WriteInt32LittleEndian(intBuf, sortedLogicalKeys.Length);
        hmac.AppendData(intBuf);

        for (var i = 0; i < sortedLogicalKeys.Length; i++)
        {
            AppendStrictUtf8String(hmac, sortedLogicalKeys[i]);
            var ciphertext = sortedCiphertexts[i];
            BinaryPrimitives.WriteInt32LittleEndian(intBuf, ciphertext.Length);
            hmac.AppendData(intBuf);
            hmac.AppendData(ciphertext);
        }

        if (!hmac.TryGetHashAndReset(destination, out var bytesWritten) || bytesWritten != TagSize)
            throw new CryptographicException("Failed to compute collection HMAC-SHA256 tag.");
    }

    private static void ComputeV2DocumentMac(
        byte formatTag,
        ReadOnlySpan<byte> bundleId,
        int formatVersion,
        string logicalKey,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> ivAndCiphertext,
        byte[] hmacKey,
        Span<byte> destination
    )
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, hmacKey);
        hmac.AppendData(_docV2Domain);

        Span<byte> header = stackalloc byte[1 + 4];
        header[0] = formatTag;
        BinaryPrimitives.WriteInt32LittleEndian(header.Slice(1, 4), formatVersion);
        hmac.AppendData(header);
        hmac.AppendData(bundleId);
        AppendStrictUtf8String(hmac, logicalKey);
        if (!salt.IsEmpty)
            hmac.AppendData(salt);
        hmac.AppendData(ivAndCiphertext);

        if (!hmac.TryGetHashAndReset(destination, out var bytesWritten) || bytesWritten != TagSize)
            throw new CryptographicException("Failed to compute v2 document HMAC-SHA256 tag.");
    }

    private static void ComputeLegacyMac(
        byte formatTag,
        int formatVersion,
        string documentKey,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> ivAndCiphertext,
        byte[] hmacKey,
        Span<byte> destination
    )
    {
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, hmacKey);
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
                ArrayPool<byte>.Shared.Return(rentedKeyBuffer, clearArray: true);
        }
    }

    private static void AppendStrictUtf8String(IncrementalHash hmac, string value)
    {
        int byteCount;
        try
        {
            byteCount = _strictUtf8.GetByteCount(value);
        }
        catch (EncoderFallbackException ex)
        {
            throw new SaveTamperDetectedException("Encrypted save bundle contains an invalid UTF-8 key.", ex);
        }

        byte[]? rented = null;
        try
        {
            Span<byte> buffer =
                byteCount <= MaxStackKeyBytes
                    ? stackalloc byte[byteCount]
                    : (rented = ArrayPool<byte>.Shared.Rent(byteCount));
            var written = _strictUtf8.GetBytes(value.AsSpan(), buffer);
            Span<byte> lenBuf = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, written);
            hmac.AppendData(lenBuf);
            hmac.AppendData(buffer.Slice(0, written));
        }
        finally
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }

    private (byte[] AesKey, byte[] HmacKey, byte[] SealKey) DeriveKeysFromPassphrase(byte[] salt)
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

    private static Aes CreateAes(byte[] aesKey)
    {
        var aes = Aes.Create();
        aes.Key = aesKey;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    private static (byte[] AesKey, byte[] HmacKey, byte[] SealKey) DeriveKeys(byte[] ikm)
    {
        var zeroSalt = new byte[32];
        var prk = Hmac(zeroSalt, ikm);
        try
        {
            var aesKey = Hmac(prk, ExpandBlockInput(_aesInfo));
            var hmacKey = Hmac(prk, ExpandBlockInput(_hmacInfo));
            var sealKey = Hmac(prk, ExpandBlockInput(_sealInfo));
            return (aesKey, hmacKey, sealKey);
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

    private sealed class OperationKeys : IDisposable
    {
        public OperationKeys(byte[] salt, byte[] aesKey, byte[] hmacKey, byte[] sealKey)
        {
            Salt = salt;
            AesKey = aesKey;
            HmacKey = hmacKey;
            SealKey = sealKey;
        }

        public byte[] Salt { get; }

        public byte[] AesKey { get; }

        public byte[] HmacKey { get; }

        public byte[] SealKey { get; }

        public void Dispose()
        {
            CryptographicOperations.ZeroMemory(AesKey);
            CryptographicOperations.ZeroMemory(HmacKey);
            CryptographicOperations.ZeroMemory(SealKey);
        }
    }

    private readonly struct SealRecord
    {
        public SealRecord(
            byte mode,
            byte domain,
            bool legacy,
            bool isSealed,
            bool hasSlot,
            int slot,
            long generation,
            byte[] bundleId,
            byte[] salt,
            byte[] collectionTag
        )
        {
            Mode = mode;
            Domain = domain;
            Legacy = legacy;
            Sealed = isSealed;
            HasSlot = hasSlot;
            Slot = slot;
            Generation = generation;
            BundleId = bundleId;
            Salt = salt;
            CollectionTag = collectionTag;
        }

        public byte Mode { get; }

        public byte Domain { get; }

        public bool Legacy { get; }

        public bool Sealed { get; }

        public bool HasSlot { get; }

        public int Slot { get; }

        public long Generation { get; }

        public byte[] BundleId { get; }

        public byte[] Salt { get; }

        public byte[] CollectionTag { get; }
    }
}
