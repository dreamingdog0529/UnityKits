using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.SaveData.Persistence;

public sealed class DirectorySaveBackend : IVersionedGenerationBackend
{
    private const string PointerFileName = "current.bin";
    private const string LockFileName = ".lock";
    private const string GenerationsDirectoryName = "generations";
    private const string V2Prefix = "v2-";
    private const string LegacyPrefix = "gen-";
    private const string StagingPrefix = ".staging-";
    private const int PhysicalHeaderMagic = unchecked((int)0x80534456);
    private const int PhysicalLayoutVersion = 2;
    private const int PhysicalLayoutVersionWithIntegrity = 3;
    private const int PhysicalHeaderSize = sizeof(int) + sizeof(int) + sizeof(byte);
    private const int Sha256Size = 32;
    private const byte FlagSealed = 1;
    private const long MaxManifestBytes = 16L * 1024 * 1024;
    private const long MaxDocumentBytes = 512L * 1024 * 1024;
    private const int MaxStackKeys = 64;
    internal const int MaxGenerationsToScan = 64;
    private const int UnlockedReadRetryLimit = 2;

    private static readonly TimeSpan _defaultLockTimeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding _strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private readonly string _fullRoot;
    private readonly SemaphoreSlim _gate;
    private readonly ILogger<DirectorySaveBackend> _logger;
    private readonly TimeSpan _lockTimeout;
    private readonly AsyncLocal<bool> _inCallback = new();

    private static readonly Action<ILogger, long, Exception?> _generationReadFailed = LoggerMessage.Define<long>(
        LogLevel.Warning,
        new EventId(1, "GenerationReadFailed"),
        "Failed to read save generation {Generation}; trying an older generation."
    );
    private static readonly Action<ILogger, Exception?> _legacyReadFailed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2, "LegacyReadFailed"),
        "Failed to read legacy save data."
    );
    private static readonly Action<ILogger, Exception?> _cleanupFailed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(3, "CleanupFailed"),
        "Failed to clean up old save generations."
    );
    private static readonly Action<ILogger, Exception?> _pointerUpdateFailed = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(4, "PointerUpdateFailed"),
        "Failed to update the save pointer hint after publishing a new generation."
    );
    private static readonly Action<ILogger, string, int, Exception?> _directorySyncFailed = LoggerMessage.Define<
        string,
        int
    >(LogLevel.Debug, new EventId(5, "DirectorySyncFailed"), "Failed to fsync directory '{Path}' (errno={Errno}).");

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _rootGates = new(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal
    );

    public DirectorySaveBackend(string rootDirectory, ILogger<DirectorySaveBackend>? logger = null)
        : this(rootDirectory, logger, _defaultLockTimeout) { }

    internal DirectorySaveBackend(string rootDirectory, ILogger<DirectorySaveBackend>? logger, TimeSpan lockTimeout)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));
        _logger = logger ?? NullLogger<DirectorySaveBackend>.Instance;
        _fullRoot = NormalizeRootPath(Path.GetFullPath(rootDirectory));
        _gate = _rootGates.GetOrAdd(_fullRoot, static _ => new SemaphoreSlim(1, 1));
        _lockTimeout = lockTimeout < TimeSpan.Zero ? TimeSpan.Zero : lockTimeout;
    }

    public string RootDirectory => _fullRoot;

    internal ILogger<DirectorySaveBackend> Logger => _logger;

    public SaveRootSealState GetRootSealState()
    {
        EnsureRootIsNotRegularFile(_fullRoot);
        if (!Directory.Exists(_fullRoot))
            return SaveRootSealState.Unsealed;

        var v2Generations = ScanV2GenerationsDescendingAt(_fullRoot);
        return InspectRootSealState(v2Generations);
    }

    public static bool HasSavedData(string rootDirectory)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));

        var fullRoot = NormalizeRootPath(Path.GetFullPath(rootDirectory));
        if (!Directory.Exists(fullRoot))
            return false;

        if (File.Exists(Path.Combine(fullRoot, "manifest.bin")))
            return true;

        if (TryReadPointerAt(fullRoot).HasValue)
            return true;

        if (ScanV2GenerationsDescendingAt(fullRoot).Count > 0)
            return true;

        return ScanLegacyGenerationsDescendingAt(fullRoot).Count > 0;
    }

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var result = await ReadWithLockAsync(verify: null, cancellationToken).ConfigureAwait(false);
        return result.Bundle;
    }

    public ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default) =>
        ReadWithLockAsync(verify: null, cancellationToken);

    public async ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        var result = await ReadWithLockAsync(verify, cancellationToken).ConfigureAwait(false);
        return result.Bundle;
    }

    public ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return ReadWithLockAsync(verify, cancellationToken);
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        await WriteWithLockAsync(
                seal: false,
                expectedGeneration: null,
                prepare: _ => bundle,
                verify: null,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    public ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    )
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        return WriteWithLockAsync(
            seal: false,
            expectedGeneration: expectedGeneration,
            prepare: _ => bundle,
            verify: null,
            cancellationToken
        );
    }

    public async ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (prepare is null)
            throw new ArgumentNullException(nameof(prepare));
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        await WriteWithLockAsync(seal, expectedGeneration: null, prepare, verify, cancellationToken)
            .ConfigureAwait(false);
    }

    public ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (prepare is null)
            throw new ArgumentNullException(nameof(prepare));
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return WriteWithLockAsync(seal, expectedGeneration, prepare, verify, cancellationToken);
    }

    private void ThrowIfReentrant()
    {
        if (_inCallback.Value)
            throw new InvalidOperationException(
                "Re-entrant backend calls are forbidden inside prepare or verify callbacks."
            );
    }

    private SaveBundle InvokePrepare(Func<SaveStamp, SaveBundle> prepare, SaveStamp stamp)
    {
        _inCallback.Value = true;
        try
        {
            return prepare(stamp) ?? throw new InvalidOperationException("Prepare callback returned null.");
        }
        finally
        {
            _inCallback.Value = false;
        }
    }

    private SaveBundle InvokeVerify(Func<SaveStamp, SaveBundle, SaveBundle> verify, SaveStamp stamp, SaveBundle bundle)
    {
        _inCallback.Value = true;
        try
        {
            return verify(stamp, bundle) ?? throw new InvalidOperationException("Verify callback returned null.");
        }
        finally
        {
            _inCallback.Value = false;
        }
    }

    private async ValueTask<SaveReadResult> ReadWithLockAsync(
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        ThrowIfReentrant();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureRootIsNotRegularFile(_fullRoot);
            if (!Directory.Exists(_fullRoot))
                return SaveReadResult.NotFound;

            using var lockStream = await TryAcquireReadLockFileAsync(cancellationToken).ConfigureAwait(false);
            if (lockStream is not null)
                return await ReadCoreAsync(verify, cancellationToken).ConfigureAwait(false);

            // 別プロセスの長い書込で排他取得が時間切れになっても、公開済み不変世代の読取を優先する。
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await ReadCoreAsync(verify, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException) when (attempt < UnlockedReadRetryLimit)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<SaveWriteResult> WriteWithLockAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        ThrowIfReentrant();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureRootIsNotRegularFile(_fullRoot);
            Directory.CreateDirectory(_fullRoot);
            using var lockStream = await AcquireLockFileAsync(cancellationToken).ConfigureAwait(false);
            return await WriteCoreAsync(seal, expectedGeneration, prepare, verify, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<FileStream> AcquireLockFileAsync(CancellationToken cancellationToken)
    {
        var lockPath = Path.Combine(_fullRoot, LockFileName);
        var stopwatch = Stopwatch.StartNew();
        var delayMs = 5;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    lockPath,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None,
                    bufferSize: 1
                );
            }
            catch (IOException ex)
                when (ex is not DirectoryNotFoundException
                    && ex is not PathTooLongException
                    && stopwatch.Elapsed < _lockTimeout
                ) { }

            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            if (delayMs < 50)
                delayMs = Math.Min(delayMs * 2, 50);
        }
    }

    private async ValueTask<FileStream?> TryAcquireReadLockFileAsync(CancellationToken cancellationToken)
    {
        var lockPath = Path.Combine(_fullRoot, LockFileName);
        if (!File.Exists(lockPath))
            return null;

        var stopwatch = Stopwatch.StartNew();
        var delayMs = 5;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (IOException ex) when (ex is not DirectoryNotFoundException && ex is not PathTooLongException)
            {
                if (stopwatch.Elapsed >= _lockTimeout)
                    return null;
            }

            await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            if (delayMs < 50)
                delayMs = Math.Min(delayMs * 2, 50);
        }
    }

    private static void EnsureRootIsNotRegularFile(string fullRoot)
    {
        if (File.Exists(fullRoot))
            throw new IOException($"Save root path '{fullRoot}' is a file, not a directory.");
    }

    private static void EnsureGenerationsDirIsNotRegularFile(string fullRoot)
    {
        var generationsDir = Path.Combine(fullRoot, GenerationsDirectoryName);
        if (File.Exists(generationsDir))
            throw new IOException($"Generations path '{generationsDir}' is a file, not a directory.");
    }

    private static string NormalizeRootPath(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.Equals(fullPath, root, StringComparison.Ordinal))
            return fullPath;
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public string DocumentFilePath(string key, SaveStamp stamp) => DocumentFilePath(_fullRoot, key, stamp);

    public static string DocumentFilePath(string rootDirectory, string key, SaveStamp stamp)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));

        var fullRoot = NormalizeRootPath(Path.GetFullPath(rootDirectory));
        if (!stamp.Legacy)
        {
            var v2Name = V2Prefix + stamp.Generation.ToString(CultureInfo.InvariantCulture);
            return Path.Combine(fullRoot, GenerationsDirectoryName, v2Name, "docs", ToHashedFileName(key));
        }

        if (stamp.Generation >= 1)
        {
            var legacyName = LegacyPrefix + stamp.Generation.ToString(CultureInfo.InvariantCulture);
            return Path.Combine(fullRoot, GenerationsDirectoryName, legacyName, "docs", ToFileName(key));
        }

        return Path.Combine(fullRoot, "docs", ToFileName(key));
    }

    public static string DocumentFilePath(string rootDirectory, string key)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));

        var fullRoot = NormalizeRootPath(Path.GetFullPath(rootDirectory));

        var latestV2 = ScanV2GenerationsDescendingAt(fullRoot);
        if (latestV2.Count > 0)
        {
            var v2Name = V2Prefix + latestV2[0].ToString(CultureInfo.InvariantCulture);
            return Path.Combine(fullRoot, GenerationsDirectoryName, v2Name, "docs", ToHashedFileName(key));
        }

        var pointer = TryReadPointerAt(fullRoot);
        var legacyGens = ScanLegacyGenerationsDescendingAt(fullRoot);
        if (legacyGens.Count > 0)
        {
            long? selectedLegacy = null;
            if (pointer is { } current)
            {
                foreach (var g in legacyGens)
                {
                    if (g <= current)
                    {
                        selectedLegacy = g;
                        break;
                    }
                }
            }
            else
            {
                selectedLegacy = legacyGens[0];
            }

            if (selectedLegacy is { } legacyGen)
            {
                return Path.Combine(
                    fullRoot,
                    GenerationsDirectoryName,
                    LegacyPrefix + legacyGen.ToString(CultureInfo.InvariantCulture),
                    "docs",
                    ToFileName(key)
                );
            }
        }

        return Path.Combine(fullRoot, "docs", ToFileName(key));
    }

    internal static void CheckLengths(long manifestBytes, long documentBytes)
    {
        if (manifestBytes < 0 || manifestBytes > MaxManifestBytes)
        {
            throw new InvalidDataException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Manifest size {0} bytes exceeds the {1}-byte limit.",
                    manifestBytes,
                    MaxManifestBytes
                )
            );
        }

        if (documentBytes < 0 || documentBytes > MaxDocumentBytes)
        {
            throw new InvalidDataException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Document size {0} bytes exceeds the {1}-byte limit.",
                    documentBytes,
                    MaxDocumentBytes
                )
            );
        }
    }

    internal static string ToHashedFileName(string key)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Key must be non-empty.", nameof(key));

        var utf8Bytes = _strictUtf8.GetBytes(key);
        return ToHashedFileName(utf8Bytes);
    }

    private static string ToHashedFileName(ReadOnlySpan<byte> utf8Key)
    {
        Span<byte> hash = stackalloc byte[Sha256Size];
        ComputeSha256(utf8Key, hash);

        Span<char> chars = stackalloc char[70];
        chars[0] = 'd';
        chars[1] = '-';
        const string hex = "0123456789abcdef";
        for (var i = 0; i < Sha256Size; i++)
        {
            var b = hash[i];
            chars[2 + (i * 2)] = hex[b >> 4];
            chars[2 + (i * 2) + 1] = hex[b & 0xF];
        }

        chars[66] = '.';
        chars[67] = 'b';
        chars[68] = 'i';
        chars[69] = 'n';
        return new string(chars);
    }

    private static void ComputeSha256(ReadOnlySpan<byte> input, Span<byte> destination)
    {
        using var sha256 = SHA256.Create();
        if (!sha256.TryComputeHash(input, destination, out var written) || written != Sha256Size)
            throw new InvalidOperationException("Failed to compute SHA-256 hash.");
    }

    internal static string ToFileName(string key)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Key must be non-empty.", nameof(key));

        var needsEscape = false;
        foreach (var c in key)
        {
            if (!IsSafeFileNameChar(c))
            {
                needsEscape = true;
                break;
            }
        }

        if (!needsEscape)
            return string.Concat(key, ".bin");

        var utf8Bytes = _strictUtf8.GetBytes(key);
        var builder = new StringBuilder(utf8Bytes.Length + 4);
        foreach (var b in utf8Bytes)
        {
            if (b < 128 && IsSafeFileNameChar((char)b))
            {
                builder.Append((char)b);
                continue;
            }

            builder.Append('%');
            builder.Append(HexDigit(b >> 4));
            builder.Append(HexDigit(b & 0xF));
        }

        builder.Append(".bin");
        return builder.ToString();
    }

    internal static byte[] BuildManifest(int formatVersion, string[] keys)
    {
        int[]? rentedByteCounts = null;
        try
        {
            Span<int> byteCounts =
                keys.Length <= MaxStackKeys
                    ? stackalloc int[keys.Length]
                    : (rentedByteCounts = ArrayPool<int>.Shared.Rent(keys.Length));

            long totalSize = sizeof(int) + sizeof(int);
            for (var i = 0; i < keys.Length; i++)
            {
                var byteCount = _strictUtf8.GetByteCount(keys[i]);
                byteCounts[i] = byteCount;
                totalSize = checked(totalSize + sizeof(int) + byteCount);
            }

            CheckLengths(totalSize, 0);

            var result = new byte[(int)totalSize];
            var span = result.AsSpan();
            var offset = 0;
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), formatVersion);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), keys.Length);
            offset += sizeof(int);

            for (var i = 0; i < keys.Length; i++)
            {
                var byteCount = byteCounts[i];
                BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), byteCount);
                offset += sizeof(int);
                var written = _strictUtf8.GetBytes(keys[i].AsSpan(), span.Slice(offset, byteCount));
                if ((uint)written > (uint)byteCount)
                    throw new InvalidOperationException("Encoding produced an invalid byte count.");
                offset += written;
            }

            return result;
        }
        finally
        {
            if (rentedByteCounts is not null)
                ArrayPool<int>.Shared.Return(rentedByteCounts);
        }
    }

    internal static (int FormatVersion, string[] Keys) ParseManifest(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        var formatVersion = ReadInt32(data, ref offset);
        if (formatVersion < 0)
            throw new InvalidDataException("Manifest format version is negative.");
        var count = ReadInt32(data, ref offset);
        if (count < 0)
            throw new InvalidDataException("Manifest key count is negative.");
        if ((long)count * sizeof(int) > data.Length - offset)
            throw new InvalidDataException("Manifest key count exceeds remaining manifest bytes.");

        var keys = count == 0 ? Array.Empty<string>() : new string[count];
        var seenKeys = count > 1 ? new HashSet<string>(count, StringComparer.Ordinal) : null;
        for (var i = 0; i < count; i++)
        {
            var byteCount = ReadInt32(data, ref offset);
            if (byteCount <= 0)
                throw new InvalidDataException("Manifest key length must be positive.");
            if (byteCount > data.Length - offset)
                throw new EndOfStreamException("Manifest is truncated in the middle of a key.");

            string key;
            try
            {
                key = _strictUtf8.GetString(data.Slice(offset, byteCount));
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("Manifest contains invalid UTF-8 key bytes.", ex);
            }

            if (seenKeys is not null && !seenKeys.Add(key))
                throw new InvalidDataException($"Manifest contains duplicate key '{key}'.");

            keys[i] = key;
            offset += byteCount;
        }

        if (offset != data.Length)
            throw new InvalidDataException($"Manifest contains {data.Length - offset} trailing bytes.");

        return (formatVersion, keys);
    }

    internal static byte[] BuildV2Manifest(int formatVersion, string[] keys, bool isSealed)
    {
        var inner = BuildManifest(formatVersion, keys);
        var totalSize = checked((long)PhysicalHeaderSize + inner.Length);
        CheckLengths(totalSize, 0);

        var result = new byte[(int)totalSize];
        var span = result.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(0, sizeof(int)), PhysicalHeaderMagic);
        BinaryPrimitives.WriteInt32LittleEndian(span.Slice(sizeof(int), sizeof(int)), PhysicalLayoutVersion);
        span[sizeof(int) + sizeof(int)] = isSealed ? FlagSealed : (byte)0;
        inner.AsSpan().CopyTo(span.Slice(PhysicalHeaderSize));
        return result;
    }

    internal static byte[] BuildV2ManifestWithIntegrity(
        int formatVersion,
        string[] keys,
        byte[][] payloads,
        bool isSealed
    )
    {
        int[]? rentedByteCounts = null;
        try
        {
            Span<int> byteCounts =
                keys.Length <= MaxStackKeys
                    ? stackalloc int[keys.Length]
                    : (rentedByteCounts = ArrayPool<int>.Shared.Rent(keys.Length));

            long bodySize = (long)PhysicalHeaderSize + sizeof(int) + sizeof(int);
            for (var i = 0; i < keys.Length; i++)
            {
                var byteCount = _strictUtf8.GetByteCount(keys[i]);
                byteCounts[i] = byteCount;
                bodySize = checked(bodySize + sizeof(int) + byteCount + sizeof(long) + Sha256Size);
            }

            var totalSize = checked(bodySize + Sha256Size);
            CheckLengths(totalSize, 0);

            var result = new byte[(int)totalSize];
            var span = result.AsSpan();
            var offset = 0;
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), PhysicalHeaderMagic);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(
                span.Slice(offset, sizeof(int)),
                PhysicalLayoutVersionWithIntegrity
            );
            offset += sizeof(int);
            span[offset] = isSealed ? FlagSealed : (byte)0;
            offset += sizeof(byte);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), formatVersion);
            offset += sizeof(int);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), keys.Length);
            offset += sizeof(int);

            for (var i = 0; i < keys.Length; i++)
            {
                var byteCount = byteCounts[i];
                BinaryPrimitives.WriteInt32LittleEndian(span.Slice(offset, sizeof(int)), byteCount);
                offset += sizeof(int);
                var written = _strictUtf8.GetBytes(keys[i].AsSpan(), span.Slice(offset, byteCount));
                if ((uint)written > (uint)byteCount)
                    throw new InvalidOperationException("Encoding produced an invalid byte count.");
                offset += written;
                BinaryPrimitives.WriteInt64LittleEndian(span.Slice(offset, sizeof(long)), payloads[i].LongLength);
                offset += sizeof(long);
                ComputeSha256(payloads[i], span.Slice(offset, Sha256Size));
                offset += Sha256Size;
            }

            ComputeSha256(span.Slice(0, offset), span.Slice(offset, Sha256Size));
            return result;
        }
        finally
        {
            if (rentedByteCounts is not null)
                ArrayPool<int>.Shared.Return(rentedByteCounts);
        }
    }

    internal static (int FormatVersion, string[] Keys, bool IsSealed) ParseV2Manifest(ReadOnlySpan<byte> data)
    {
        var parsed = ParseV2ManifestWithIntegrity(data);
        return (parsed.FormatVersion, parsed.Keys, parsed.IsSealed);
    }

    private static (
        int FormatVersion,
        string[] Keys,
        bool IsSealed,
        (long Length, byte[] Hash)[]? Integrity
    ) ParseV2ManifestWithIntegrity(ReadOnlySpan<byte> data)
    {
        if (data.Length < PhysicalHeaderSize)
            throw new EndOfStreamException("Manifest ended unexpectedly in physical header.");

        var magic = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(0, sizeof(int)));
        if (magic != PhysicalHeaderMagic)
            throw new InvalidDataException("Manifest physical header magic is invalid.");

        var layoutVersion = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(sizeof(int), sizeof(int)));
        if (layoutVersion != PhysicalLayoutVersion && layoutVersion != PhysicalLayoutVersionWithIntegrity)
        {
            throw new InvalidDataException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Unsupported manifest physical layout version {0}.",
                    layoutVersion
                )
            );
        }

        var flags = data[sizeof(int) + sizeof(int)];
        if ((flags & ~FlagSealed) != 0)
        {
            throw new InvalidDataException(
                string.Format(CultureInfo.InvariantCulture, "Unsupported manifest flags 0x{0:X2}.", flags)
            );
        }

        var isSealed = (flags & FlagSealed) != 0;
        if (layoutVersion == PhysicalLayoutVersion)
        {
            var (formatVersion, keys) = ParseManifest(data.Slice(PhysicalHeaderSize));
            return (formatVersion, keys, isSealed, null);
        }

        if (data.Length < PhysicalHeaderSize + sizeof(int) + sizeof(int) + Sha256Size)
            throw new EndOfStreamException("Manifest v3 ended unexpectedly before integrity footer.");

        var bodyLength = data.Length - Sha256Size;
        Span<byte> expectedHash = stackalloc byte[Sha256Size];
        ComputeSha256(data.Slice(0, bodyLength), expectedHash);
        if (!CryptographicOperations.FixedTimeEquals(expectedHash, data.Slice(bodyLength, Sha256Size)))
            throw new InvalidDataException("Manifest v3 integrity hash mismatch.");

        var body = data.Slice(PhysicalHeaderSize, bodyLength - PhysicalHeaderSize);
        var offset = 0;
        var v3FormatVersion = ReadInt32(body, ref offset);
        if (v3FormatVersion < 0)
            throw new InvalidDataException("Manifest format version is negative.");
        var count = ReadInt32(body, ref offset);
        if (count < 0)
            throw new InvalidDataException("Manifest key count is negative.");
        var minEntryBytes = (long)sizeof(int) + sizeof(long) + Sha256Size;
        if ((long)count * minEntryBytes > body.Length - offset)
            throw new InvalidDataException("Manifest key count exceeds remaining manifest bytes.");

        var v3Keys = count == 0 ? Array.Empty<string>() : new string[count];
        var integrity = count == 0 ? Array.Empty<(long Length, byte[] Hash)>() : new (long Length, byte[] Hash)[count];
        var seenKeys = count > 1 ? new HashSet<string>(count, StringComparer.Ordinal) : null;
        for (var i = 0; i < count; i++)
        {
            var byteCount = ReadInt32(body, ref offset);
            if (byteCount <= 0)
                throw new InvalidDataException("Manifest key length must be positive.");
            if (byteCount > body.Length - offset)
                throw new EndOfStreamException("Manifest is truncated in the middle of a key.");

            string key;
            try
            {
                key = _strictUtf8.GetString(body.Slice(offset, byteCount));
            }
            catch (DecoderFallbackException ex)
            {
                throw new InvalidDataException("Manifest contains invalid UTF-8 key bytes.", ex);
            }

            if (seenKeys is not null && !seenKeys.Add(key))
                throw new InvalidDataException($"Manifest contains duplicate key '{key}'.");

            offset += byteCount;
            if (body.Length - offset < sizeof(long) + Sha256Size)
                throw new EndOfStreamException("Manifest is truncated in document integrity entry.");

            var docLength = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(offset, sizeof(long)));
            if (docLength < 0 || docLength > MaxDocumentBytes)
                throw new InvalidDataException("Manifest document length is out of range.");
            offset += sizeof(long);

            var docHash = body.Slice(offset, Sha256Size).ToArray();
            offset += Sha256Size;

            v3Keys[i] = key;
            integrity[i] = (docLength, docHash);
        }

        if (offset != body.Length)
            throw new InvalidDataException($"Manifest contains {body.Length - offset} trailing bytes.");

        return (v3FormatVersion, v3Keys, isSealed, integrity);
    }

    internal static bool IsCanonicalV2GenerationName(string name, out long generation) =>
        TryParseCanonicalGeneration(name, V2Prefix, out generation);

    private static bool TryParseCanonicalGeneration(string name, string prefix, out long generation)
    {
        generation = 0;
        if (!name.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        var suffix = name.AsSpan(prefix.Length);
        if (!long.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed < 1)
            return false;

        if (!string.Equals(name, prefix + parsed.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            return false;

        generation = parsed;
        return true;
    }

    private async ValueTask<SaveReadResult> ReadCoreAsync(
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        EnsureRootIsNotRegularFile(_fullRoot);
        if (!Directory.Exists(_fullRoot))
            return SaveReadResult.NotFound;

        EnsureGenerationsDirIsNotRegularFile(_fullRoot);

        Exception? firstFailure = null;
        Exception? firstVerifyFailure = null;
        List<long>? skippedGenerations = null;

        var v2Generations = ScanV2GenerationsDescendingAt(_fullRoot);
        var rootSealState = InspectRootSealState(v2Generations);

        if (rootSealState == SaveRootSealState.Sealed && verify is null)
            throw new InvalidOperationException("Cannot read a sealed save root without verification.");

        var v2Limit = Math.Min(v2Generations.Count, MaxGenerationsToScan);
        for (var i = 0; i < v2Limit; i++)
        {
            var generation = v2Generations[i];
            cancellationToken.ThrowIfCancellationRequested();
            var dir = V2GenerationDirectory(generation);
            var genSealState = PeekV2SealState(dir);

            if (rootSealState == SaveRootSealState.Sealed)
            {
                if (genSealState == SaveRootSealState.Unsealed)
                {
                    throw new SaveTamperDetectedException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Unsealed generation v2-{0} detected in a sealed save root.",
                            generation
                        )
                    );
                }

                if (genSealState == SaveRootSealState.Indeterminate)
                {
                    throw new SaveTamperDetectedException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Corrupted or unreadable manifest header in sealed save root at generation v2-{0}.",
                            generation
                        )
                    );
                }
            }
            else if (genSealState == SaveRootSealState.Indeterminate)
            {
                // 封印フラグを判定できない破損ヘッダは平文への降格や旧形式へのフォールバックを許さない。
                var message = string.Format(
                    CultureInfo.InvariantCulture,
                    "Manifest header for generation v2-{0} is unreadable or corrupted; sealing state cannot be determined.",
                    generation
                );
                if (verify is not null)
                    throw new SaveTamperDetectedException(message);
                throw new InvalidDataException(message);
            }

            SaveBundle bundle;
            bool isSealed;
            try
            {
                (bundle, isSealed) = await ReadV2BundleFromDirectoryAsync(dir, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                if (rootSealState == SaveRootSealState.Sealed)
                {
                    throw new SaveTamperDetectedException(
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "Sealed save generation v2-{0} failed integrity verification.",
                            generation
                        ),
                        ex
                    );
                }

                _generationReadFailed(_logger, generation, ex);
                (skippedGenerations ??= new List<long>()).Add(generation);
                firstFailure ??= ex;
                continue;
            }

            var stamp = new SaveStamp(slot: null, generation: generation, legacy: false, isSealed: isSealed);
            if (verify is null)
            {
                return skippedGenerations is { Count: > 0 }
                    ? SaveReadResult.Fallback(bundle, stamp, skippedGenerations)
                    : SaveReadResult.Loaded(bundle, stamp);
            }

            try
            {
                var verified = InvokeVerify(verify, stamp, bundle);
                return skippedGenerations is { Count: > 0 }
                    ? SaveReadResult.Fallback(verified, stamp, skippedGenerations)
                    : SaveReadResult.Loaded(verified, stamp);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (isSealed || rootSealState == SaveRootSealState.Sealed)
                    ExceptionDispatchInfo.Capture(ex).Throw();

                _generationReadFailed(_logger, generation, ex);
                (skippedGenerations ??= new List<long>()).Add(generation);
                firstVerifyFailure ??= ex;
                firstFailure ??= ex;
            }
        }

        if (firstVerifyFailure is not null)
            ExceptionDispatchInfo.Capture(firstVerifyFailure).Throw();

        if (rootSealState != SaveRootSealState.Unsealed && firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();

        if (v2Generations.Count > MaxGenerationsToScan && firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();

        var pointer = TryReadPointerAt(_fullRoot);
        var allLegacy = ScanLegacyGenerationsDescendingAt(_fullRoot);
        var legacyCandidates = new List<long>();
        if (pointer is { } current)
        {
            foreach (var g in allLegacy)
            {
                if (g <= current)
                    legacyCandidates.Add(g);
            }
        }
        else
        {
            legacyCandidates.AddRange(allLegacy);
        }

        var legacyLimit = Math.Min(legacyCandidates.Count, MaxGenerationsToScan);
        for (var i = 0; i < legacyLimit; i++)
        {
            var generation = legacyCandidates[i];
            cancellationToken.ThrowIfCancellationRequested();
            SaveBundle bundle;
            try
            {
                bundle = await ReadLegacyBundleFromDirectoryAsync(
                        LegacyGenerationDirectory(generation),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _generationReadFailed(_logger, generation, ex);
                (skippedGenerations ??= new List<long>()).Add(generation);
                firstFailure ??= ex;
                continue;
            }

            var stamp = new SaveStamp(slot: null, generation: generation, legacy: true, isSealed: false);
            if (verify is null)
            {
                return skippedGenerations is { Count: > 0 }
                    ? SaveReadResult.Fallback(bundle, stamp, skippedGenerations)
                    : SaveReadResult.Loaded(bundle, stamp);
            }

            var verified = InvokeVerify(verify, stamp, bundle);
            return skippedGenerations is { Count: > 0 }
                ? SaveReadResult.Fallback(verified, stamp, skippedGenerations)
                : SaveReadResult.Loaded(verified, stamp);
        }

        var legacyManifest = Path.Combine(_fullRoot, "manifest.bin");
        if (File.Exists(legacyManifest))
        {
            cancellationToken.ThrowIfCancellationRequested();
            SaveBundle? legacyBundle = null;
            try
            {
                legacyBundle = await ReadLegacyBundleFromDirectoryAsync(_fullRoot, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _legacyReadFailed(_logger, ex);
                firstFailure ??= ex;
            }

            if (legacyBundle is not null)
            {
                var stamp = new SaveStamp(slot: null, generation: 0, legacy: true, isSealed: false);
                if (verify is null)
                {
                    return skippedGenerations is { Count: > 0 }
                        ? SaveReadResult.Fallback(legacyBundle, stamp, skippedGenerations)
                        : SaveReadResult.Loaded(legacyBundle, stamp);
                }

                var verified = InvokeVerify(verify, stamp, legacyBundle);
                return skippedGenerations is { Count: > 0 }
                    ? SaveReadResult.Fallback(verified, stamp, skippedGenerations)
                    : SaveReadResult.Loaded(verified, stamp);
            }
        }

        if (firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();

        return SaveReadResult.NotFound;
    }

    private async ValueTask<SaveWriteResult> WriteCoreAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureGenerationsDirIsNotRegularFile(_fullRoot);

        var maxExisting = ScanMaxCanonicalGeneration();
        var pointer = TryReadPointerAt(_fullRoot);
        if (maxExisting == long.MaxValue || pointer == long.MaxValue)
            throw new OverflowException("Save generation number has reached long.MaxValue.");

        var existingV2 = ScanV2GenerationsDescendingAt(_fullRoot);
        var rootSealState = InspectRootSealState(existingV2);

        if (!seal && rootSealState == SaveRootSealState.Sealed)
            throw new InvalidOperationException("Cannot overwrite a sealed save root with an unsealed write.");

        if (rootSealState == SaveRootSealState.Indeterminate)
        {
            throw new SaveHistoryUnverifiableException(
                "Existing v2 save history has an unreadable or corrupted manifest header; refusing to publish."
            );
        }

        if (expectedGeneration.HasValue)
        {
            var actualGen = ResolveCurrentEffectiveGeneration(existingV2, pointer);
            if (expectedGeneration.Value != actualGen)
                throw new SaveGenerationConflictException(expectedGeneration.Value, actualGen);
        }

        var next = checked(maxExisting + 1);
        var hadExistingV2 = existingV2.Count > 0;
        var verifiedBackupGen = await FindVerifiedBackupGenerationAsync(existingV2, verify, cancellationToken)
            .ConfigureAwait(false);

        if (hadExistingV2 && !verifiedBackupGen.HasValue)
        {
            throw new SaveHistoryUnverifiableException(
                "Existing v2 save generations could not be verified as a backup; refusing to publish to preserve existing history."
            );
        }

        var stamp = new SaveStamp(slot: null, generation: next, legacy: false, isSealed: seal);
        var bundle = InvokePrepare(prepare, stamp);

        if (bundle.FormatVersion < 0)
            throw new InvalidDataException("Bundle format version is negative.");

        var count = bundle.Documents.Count;
        var keys = count == 0 ? Array.Empty<string>() : new string[count];
        var payloads = count == 0 ? Array.Empty<byte[]>() : new byte[count][];
        var physicalNames = count == 0 ? Array.Empty<string>() : new string[count];
        var seenKeys = count > 1 ? new HashSet<string>(count, StringComparer.Ordinal) : null;
        var seenFiles = count > 1 ? new HashSet<string>(count, StringComparer.OrdinalIgnoreCase) : null;

        long manifestLength = checked((long)PhysicalHeaderSize + sizeof(int) + sizeof(int) + Sha256Size);
        var index = 0;
        foreach (var pair in bundle.Documents)
        {
            if (string.IsNullOrEmpty(pair.Key))
                throw new ArgumentException("Document key must be non-empty.");
            if (pair.Value is null)
                throw new ArgumentException($"Document '{pair.Key}' has a null payload.");
            if (seenKeys is not null && !seenKeys.Add(pair.Key))
                throw new InvalidDataException($"Bundle contains duplicate key '{pair.Key}'.");

            var keyUtf8 = _strictUtf8.GetBytes(pair.Key);
            manifestLength = checked(manifestLength + sizeof(int) + keyUtf8.Length + sizeof(long) + Sha256Size);
            CheckLengths(manifestLength, pair.Value.LongLength);

            var fileName = ToHashedFileName(keyUtf8);
            if (seenFiles is not null && !seenFiles.Add(fileName))
                throw new InvalidDataException($"Document key '{pair.Key}' collides with another physical file name.");

            keys[index] = pair.Key;
            payloads[index] = pair.Value;
            physicalNames[index] = fileName;
            index++;
        }

        if (count == 0)
            CheckLengths(manifestLength, 0);

        var manifestBytes = BuildV2ManifestWithIntegrity(bundle.FormatVersion, keys, payloads, seal);
        cancellationToken.ThrowIfCancellationRequested();

        // 電源断等で残留した未公開作業領域を公開前に回収して容量枯渇を防ぐ。
        CleanupStaleStagingAndTempFiles();

        var generationsDir = Path.Combine(_fullRoot, GenerationsDirectoryName);
        var stagingDir = Path.Combine(generationsDir, StagingPrefix + Guid.NewGuid().ToString("N"));
        var stagingDocs = Path.Combine(stagingDir, "docs");

        var published = false;
        try
        {
            Directory.CreateDirectory(generationsDir);
            Directory.CreateDirectory(stagingDir);
            Directory.CreateDirectory(stagingDocs);

            var writeTasks = new Task[count];
            var started = 0;
            try
            {
                for (var i = 0; i < count; i++)
                {
                    writeTasks[i] = WriteAllBytesCreateNewAsync(
                            Path.Combine(stagingDocs, physicalNames[i]),
                            payloads[i],
                            cancellationToken
                        )
                        .AsTask();
                    started++;
                }

                await Task.WhenAll(writeTasks).ConfigureAwait(false);
            }
            catch
            {
                for (var i = 0; i < started; i++)
                {
                    try
                    {
                        await writeTasks[i].ConfigureAwait(false);
                    }
                    catch { }
                }

                throw;
            }

            await WriteAllBytesCreateNewAsync(
                    Path.Combine(stagingDir, "manifest.bin"),
                    manifestBytes,
                    cancellationToken
                )
                .ConfigureAwait(false);

            TryFsyncDirectory(stagingDocs);
            TryFsyncDirectory(stagingDir);

            var (readBackBundle, readBackSealed) = await ReadV2BundleFromDirectoryAsync(stagingDir, cancellationToken)
                .ConfigureAwait(false);
            if (
                readBackBundle.FormatVersion != bundle.FormatVersion
                || readBackSealed != seal
                || readBackBundle.Documents.Count != count
            )
            {
                throw new InvalidDataException("Staged save generation failed read-back verification.");
            }

            for (var i = 0; i < count; i++)
            {
                if (
                    !readBackBundle.Documents.TryGetValue(keys[i], out var actualBytes)
                    || !actualBytes.AsSpan().SequenceEqual(payloads[i])
                )
                {
                    throw new InvalidDataException($"Staged document '{keys[i]}' failed read-back byte verification.");
                }
            }

            if (verify is not null)
                InvokeVerify(verify, stamp, readBackBundle);

            cancellationToken.ThrowIfCancellationRequested();

            var targetDir = V2GenerationDirectory(next);
            if (Directory.Exists(targetDir))
                throw new IOException($"Target generation directory '{targetDir}' already exists.");

            Directory.Move(stagingDir, targetDir);
            published = true;
            TryFsyncDirectory(generationsDir);
        }
        catch
        {
            if (!published)
                TryDeleteDirectory(stagingDir);

            throw;
        }

        if (!hadExistingV2 || verifiedBackupGen.HasValue)
        {
            CleanupOldGenerations(
                keepNew: next,
                keepBackup: verifiedBackupGen,
                canDeleteLegacy: verifiedBackupGen.HasValue
            );
        }

        // 旧世代が残っている移行期間中は旧公開境界を保つため pointer を v2 番号で上書きしない。
        if (!HasLegacyGenerationsAt(_fullRoot))
            TrySwitchPointer(next);

        return new SaveWriteResult(stamp);
    }

    private long ResolveCurrentEffectiveGeneration(List<long> existingV2, long? pointer)
    {
        if (existingV2.Count > 0)
            return existingV2[0];

        var legacyGens = ScanLegacyGenerationsDescendingAt(_fullRoot);
        if (legacyGens.Count > 0)
        {
            if (pointer is { } current)
            {
                foreach (var g in legacyGens)
                {
                    if (g <= current)
                        return g;
                }
            }
            else
            {
                return legacyGens[0];
            }
        }

        return 0;
    }

    private async ValueTask<long?> FindVerifiedBackupGenerationAsync(
        List<long> existingV2,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        var limit = Math.Min(existingV2.Count, MaxGenerationsToScan);
        for (var i = 0; i < limit; i++)
        {
            var generation = existingV2[i];
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var (bundle, isSealed) = await ReadV2BundleFromDirectoryAsync(
                        V2GenerationDirectory(generation),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                if (verify is not null)
                {
                    var stamp = new SaveStamp(slot: null, generation: generation, legacy: false, isSealed: isSealed);
                    InvokeVerify(verify, stamp, bundle);
                }

                return generation;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                throw;
            }
            catch { }
        }

        return null;
    }

    private SaveRootSealState InspectRootSealState(List<long> v2Generations)
    {
        var sawIndeterminate = false;
        var limit = Math.Min(v2Generations.Count, MaxGenerationsToScan);
        for (var i = 0; i < limit; i++)
        {
            var state = PeekV2SealState(V2GenerationDirectory(v2Generations[i]));
            if (state == SaveRootSealState.Sealed)
                return SaveRootSealState.Sealed;
            if (state == SaveRootSealState.Indeterminate)
                sawIndeterminate = true;
        }

        return sawIndeterminate ? SaveRootSealState.Indeterminate : SaveRootSealState.Unsealed;
    }

    private static SaveRootSealState PeekV2SealState(string directory)
    {
        var manifestPath = Path.Combine(directory, "manifest.bin");
        if (!File.Exists(manifestPath))
            return SaveRootSealState.Indeterminate;

        try
        {
            using var stream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096
            );
            var fileLength = stream.Length;
            if (fileLength < PhysicalHeaderSize || fileLength > MaxManifestBytes)
                return SaveRootSealState.Indeterminate;

            Span<byte> header = stackalloc byte[PhysicalHeaderSize];
            var totalRead = 0;
            while (totalRead < PhysicalHeaderSize)
            {
                var read = stream.Read(header.Slice(totalRead));
                if (read == 0)
                    return SaveRootSealState.Indeterminate;
                totalRead += read;
            }

            var magic = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(0, sizeof(int)));
            if (magic != PhysicalHeaderMagic)
                return SaveRootSealState.Indeterminate;

            var layoutVersion = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(sizeof(int), sizeof(int)));
            if (layoutVersion != PhysicalLayoutVersion && layoutVersion != PhysicalLayoutVersionWithIntegrity)
                return SaveRootSealState.Indeterminate;

            var flags = header[sizeof(int) + sizeof(int)];
            if ((flags & ~FlagSealed) != 0)
                return SaveRootSealState.Indeterminate;

            if (layoutVersion == PhysicalLayoutVersionWithIntegrity)
            {
                var length = (int)fileLength;
                if (length < PhysicalHeaderSize + sizeof(int) + sizeof(int) + Sha256Size)
                    return SaveRootSealState.Indeterminate;

                var buffer = ArrayPool<byte>.Shared.Rent(length);
                try
                {
                    header.CopyTo(buffer);
                    var offset = PhysicalHeaderSize;
                    while (offset < length)
                    {
                        var read = stream.Read(buffer, offset, length - offset);
                        if (read == 0)
                            return SaveRootSealState.Indeterminate;
                        offset += read;
                    }

                    var bodyLength = length - Sha256Size;
                    Span<byte> expectedHash = stackalloc byte[Sha256Size];
                    ComputeSha256(buffer.AsSpan(0, bodyLength), expectedHash);
                    if (!CryptographicOperations.FixedTimeEquals(expectedHash, buffer.AsSpan(bodyLength, Sha256Size)))
                        return SaveRootSealState.Indeterminate;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }

            return (flags & FlagSealed) != 0 ? SaveRootSealState.Sealed : SaveRootSealState.Unsealed;
        }
        catch (IOException)
        {
            return SaveRootSealState.Indeterminate;
        }
    }

    private void TrySwitchPointer(long generation)
    {
        var pointerPath = Path.Combine(_fullRoot, PointerFileName);
        var tempPath = Path.Combine(_fullRoot, "current." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            Span<byte> bytes = stackalloc byte[sizeof(long)];
            BinaryPrimitives.WriteInt64LittleEndian(bytes, generation);
            using (
                var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 1
                )
            )
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(pointerPath))
                File.Replace(tempPath, pointerPath, destinationBackupFileName: null);
            else
                File.Move(tempPath, pointerPath);

            TryFsyncDirectory(_fullRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _pointerUpdateFailed(_logger, ex);
            TryDeleteFile(tempPath);
        }
    }

    private static long? TryReadPointerAt(string fullRoot)
    {
        var pointerPath = Path.Combine(fullRoot, PointerFileName);
        if (!File.Exists(pointerPath))
            return null;

        try
        {
            using var stream = new FileStream(
                pointerPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: sizeof(long)
            );
            if (stream.Length != sizeof(long))
                return null;

            Span<byte> bytes = stackalloc byte[sizeof(long)];
            var totalRead = 0;
            while (totalRead < sizeof(long))
            {
                var read = stream.Read(bytes.Slice(totalRead));
                if (read == 0)
                    return null;
                totalRead += read;
            }

            var generation = BinaryPrimitives.ReadInt64LittleEndian(bytes);
            return generation >= 1 ? generation : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private string V2GenerationDirectory(long generation) =>
        Path.Combine(_fullRoot, GenerationsDirectoryName, V2Prefix + generation.ToString(CultureInfo.InvariantCulture));

    private string LegacyGenerationDirectory(long generation) =>
        Path.Combine(
            _fullRoot,
            GenerationsDirectoryName,
            LegacyPrefix + generation.ToString(CultureInfo.InvariantCulture)
        );

    private long ScanMaxCanonicalGeneration()
    {
        long max = 0;
        var generationsDir = Path.Combine(_fullRoot, GenerationsDirectoryName);
        if (!Directory.Exists(generationsDir))
            return max;

        foreach (var dir in Directory.GetDirectories(generationsDir))
        {
            var name = Path.GetFileName(dir);
            if (TryParseCanonicalGeneration(name, V2Prefix, out var v2Gen) && v2Gen > max)
            {
                max = v2Gen;
            }
            else if (TryParseCanonicalGeneration(name, LegacyPrefix, out var legacyGen) && legacyGen > max)
            {
                max = legacyGen;
            }
        }

        return max;
    }

    private static List<long> ScanV2GenerationsDescendingAt(string fullRoot)
    {
        var result = new List<long>();
        var generationsDir = Path.Combine(fullRoot, GenerationsDirectoryName);
        if (!Directory.Exists(generationsDir))
            return result;

        foreach (var dir in Directory.GetDirectories(generationsDir))
        {
            var name = Path.GetFileName(dir);
            if (TryParseCanonicalGeneration(name, V2Prefix, out var generation))
                result.Add(generation);
        }

        result.Sort(static (a, b) => b.CompareTo(a));
        return result;
    }

    private static List<long> ScanLegacyGenerationsDescendingAt(string fullRoot)
    {
        var result = new List<long>();
        var generationsDir = Path.Combine(fullRoot, GenerationsDirectoryName);
        if (!Directory.Exists(generationsDir))
            return result;

        foreach (var dir in Directory.GetDirectories(generationsDir))
        {
            var name = Path.GetFileName(dir);
            if (TryParseCanonicalGeneration(name, LegacyPrefix, out var generation))
                result.Add(generation);
        }

        result.Sort(static (a, b) => b.CompareTo(a));
        return result;
    }

    private static bool HasLegacyGenerationsAt(string fullRoot) =>
        ScanLegacyGenerationsDescendingAt(fullRoot).Count > 0;

    private void CleanupStaleStagingAndTempFiles()
    {
        var generationsDir = Path.Combine(_fullRoot, GenerationsDirectoryName);
        if (Directory.Exists(generationsDir))
        {
            try
            {
                foreach (var dir in Directory.GetDirectories(generationsDir, StagingPrefix + "*"))
                    TryDeleteDirectory(dir);
            }
            catch (IOException ex)
            {
                _cleanupFailed(_logger, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                _cleanupFailed(_logger, ex);
            }
        }

        TryDeleteDirectory(Path.Combine(_fullRoot, ".staging"));

        try
        {
            foreach (var temp in Directory.GetFiles(_fullRoot, "current.*.tmp"))
                TryDeleteFile(temp);
        }
        catch (IOException ex)
        {
            _cleanupFailed(_logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _cleanupFailed(_logger, ex);
        }
    }

    private void CleanupOldGenerations(long keepNew, long? keepBackup, bool canDeleteLegacy)
    {
        // 公開後の掃除失敗で書込結果を失敗扱いしないよう列挙を含めて捕まえる。
        try
        {
            foreach (var generation in ScanV2GenerationsDescendingAt(_fullRoot))
            {
                if (generation == keepNew || generation == keepBackup)
                    continue;

                TryDeleteDirectory(V2GenerationDirectory(generation));
            }

            CleanupStaleStagingAndTempFiles();

            if (canDeleteLegacy)
            {
                foreach (var generation in ScanLegacyGenerationsDescendingAt(_fullRoot))
                    TryDeleteDirectory(LegacyGenerationDirectory(generation));

                TryDeleteFile(Path.Combine(_fullRoot, "manifest.bin"));
                TryDeleteDirectory(Path.Combine(_fullRoot, "docs"));
            }

            var generationsDir = Path.Combine(_fullRoot, GenerationsDirectoryName);
            if (Directory.Exists(generationsDir))
                TryFsyncDirectory(generationsDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _cleanupFailed(_logger, ex);
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (IOException ex)
        {
            _cleanupFailed(_logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _cleanupFailed(_logger, ex);
        }
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException ex)
        {
            _cleanupFailed(_logger, ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _cleanupFailed(_logger, ex);
        }
    }

    private static async ValueTask<(SaveBundle Bundle, bool IsSealed)> ReadV2BundleFromDirectoryAsync(
        string directory,
        CancellationToken cancellationToken
    )
    {
        var manifestPath = Path.Combine(directory, "manifest.bin");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException($"Manifest file '{manifestPath}' is missing.");

        int formatVersion;
        string[] keys;
        bool isSealed;
        (long Length, byte[] Hash)[]? integrity;

        var (manifestBuffer, manifestLength) = await ReadPooledAsync(manifestPath, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            (formatVersion, keys, isSealed, integrity) = ParseV2ManifestWithIntegrity(
                manifestBuffer.AsSpan(0, manifestLength)
            );
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifestBuffer);
        }

        var paths = keys.Length == 0 ? Array.Empty<string>() : new string[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            var path = Path.Combine(directory, "docs", ToHashedFileName(keys[i]));
            if (!File.Exists(path))
                throw new InvalidDataException($"Manifest lists document '{keys[i]}' but file '{path}' is missing.");
            paths[i] = path;
        }

        var readTasks = new Task<byte[]>[keys.Length];
        var started = 0;
        try
        {
            for (var i = 0; i < keys.Length; i++)
            {
                readTasks[i] = ReadAllBytesAsync(paths[i], cancellationToken).AsTask();
                started++;
            }

            await Task.WhenAll(readTasks).ConfigureAwait(false);
        }
        catch
        {
            for (var i = 0; i < started; i++)
            {
                try
                {
                    await readTasks[i].ConfigureAwait(false);
                }
                catch { }
            }

            throw;
        }

        var documents = new Dictionary<string, byte[]>(keys.Length, StringComparer.Ordinal);
        for (var i = 0; i < keys.Length; i++)
        {
            var payload = readTasks[i].Result;
            if (integrity is not null)
                VerifyDocumentIntegrity(keys[i], payload, integrity[i].Length, integrity[i].Hash);

            documents[keys[i]] = payload;
        }

        return (new SaveBundle(formatVersion, documents), isSealed);
    }

    private static void VerifyDocumentIntegrity(string key, byte[] payload, long expectedLength, byte[] expectedHash)
    {
        if (payload.LongLength != expectedLength)
        {
            throw new InvalidDataException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Document '{0}' length {1} does not match manifest length {2}.",
                    key,
                    payload.LongLength,
                    expectedLength
                )
            );
        }

        Span<byte> actualHash = stackalloc byte[Sha256Size];
        ComputeSha256(payload, actualHash);
        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            throw new InvalidDataException($"Document '{key}' SHA-256 hash does not match manifest.");
    }

    private static async ValueTask<SaveBundle> ReadLegacyBundleFromDirectoryAsync(
        string directory,
        CancellationToken cancellationToken
    )
    {
        var manifestPath = Path.Combine(directory, "manifest.bin");
        if (!File.Exists(manifestPath))
            throw new InvalidDataException($"Manifest file '{manifestPath}' is missing.");

        int formatVersion;
        string[] keys;

        var (manifestBuffer, manifestLength) = await ReadPooledAsync(manifestPath, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            (formatVersion, keys) = ParseManifest(manifestBuffer.AsSpan(0, manifestLength));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifestBuffer);
        }

        var docsDir = Path.Combine(directory, "docs");
        var paths = keys.Length == 0 ? Array.Empty<string>() : new string[keys.Length];
        var fileNames = keys.Length == 0 ? Array.Empty<string>() : new string[keys.Length];
        var hasCaseInsensitiveCollision = false;
        if (keys.Length > 1)
        {
            var seenIgnoreCase = new HashSet<string>(keys.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < keys.Length; i++)
            {
                var fileName = ToFileName(keys[i]);
                fileNames[i] = fileName;
                if (!seenIgnoreCase.Add(fileName))
                    hasCaseInsensitiveCollision = true;
            }
        }
        else if (keys.Length == 1)
        {
            fileNames[0] = ToFileName(keys[0]);
        }

        if (hasCaseInsensitiveCollision)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                throw new InvalidDataException(
                    "Legacy manifest contains keys that collide on a case-insensitive file system."
                );
            }

            // Linux 上でも大小同一視マウントでは実ファイル名が一方しか列挙されないため実体独立性を確認する。
            var actualEntries = new HashSet<string>(StringComparer.Ordinal);
            if (Directory.Exists(docsDir))
            {
                foreach (var entry in Directory.EnumerateFiles(docsDir))
                    actualEntries.Add(Path.GetFileName(entry));
            }

            for (var i = 0; i < fileNames.Length; i++)
            {
                if (!actualEntries.Contains(fileNames[i]))
                {
                    throw new InvalidDataException(
                        $"Legacy document '{keys[i]}' cannot be verified as a distinct physical file."
                    );
                }
            }
        }

        for (var i = 0; i < keys.Length; i++)
        {
            var path = Path.Combine(docsDir, fileNames[i]);
            if (!File.Exists(path))
                throw new InvalidDataException($"Manifest lists document '{keys[i]}' but file '{path}' is missing.");
            paths[i] = path;
        }

        var readTasks = new Task<byte[]>[keys.Length];
        var started = 0;
        try
        {
            for (var i = 0; i < keys.Length; i++)
            {
                readTasks[i] = ReadAllBytesAsync(paths[i], cancellationToken).AsTask();
                started++;
            }

            await Task.WhenAll(readTasks).ConfigureAwait(false);
        }
        catch
        {
            for (var i = 0; i < started; i++)
            {
                try
                {
                    await readTasks[i].ConfigureAwait(false);
                }
                catch { }
            }

            throw;
        }

        var documents = new Dictionary<string, byte[]>(keys.Length, StringComparer.Ordinal);
        for (var i = 0; i < keys.Length; i++)
            documents[keys[i]] = readTasks[i].Result;

        return new SaveBundle(formatVersion, documents);
    }

    private static bool IsSafeFileNameChar(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_';

    private static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);

    private static int ReadInt32(ReadOnlySpan<byte> data, ref int offset)
    {
        if (data.Length - offset < sizeof(int))
            throw new EndOfStreamException("Manifest ended unexpectedly.");
        var value = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, sizeof(int)));
        offset += sizeof(int);
        return value;
    }

    private static async ValueTask<(byte[] Buffer, int Length)> ReadPooledAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true
        );
        var fileLength = stream.Length;
        CheckLengths(fileLength, 0);

        var length = (int)fileLength;
        var buffer = ArrayPool<byte>.Shared.Rent(Math.Max(length, 1));
        try
        {
            var totalRead = 0;
            while (totalRead < length)
            {
                var read = await stream
                    .ReadAsync(buffer.AsMemory(totalRead, length - totalRead), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                    break;
                totalRead += read;
            }

            if (totalRead != length)
            {
                throw new EndOfStreamException(
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Manifest file '{0}' ended after {1} bytes; expected {2} bytes.",
                        path,
                        totalRead,
                        length
                    )
                );
            }

            return (buffer, totalRead);
        }
        catch
        {
            ArrayPool<byte>.Shared.Return(buffer);
            throw;
        }
    }

    private static async ValueTask<byte[]> ReadAllBytesAsync(string path, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: true
        );
        var fileLength = stream.Length;
        CheckLengths(0, fileLength);

        var length = (int)fileLength;
        var buffer = new byte[length];
        var totalRead = 0;
        while (totalRead < length)
        {
            var read = await stream
                .ReadAsync(buffer.AsMemory(totalRead, length - totalRead), cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                break;
            totalRead += read;
        }

        if (totalRead != length)
        {
            throw new EndOfStreamException(
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Document file '{0}' ended after {1} bytes; expected {2} bytes.",
                    path,
                    totalRead,
                    length
                )
            );
        }

        return buffer;
    }

    private static async ValueTask WriteAllBytesCreateNewAsync(
        string path,
        byte[] bytes,
        CancellationToken cancellationToken
    )
    {
        using var stream = new FileStream(
            path,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true
        );
        await stream.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private void TryFsyncDirectory(string directoryPath)
    {
        // Windows の通常ハンドルはディレクトリに対する FlushFileBuffers を提供しないため POSIX のみ同期する。
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return;

        var utf8Length = _strictUtf8.GetByteCount(directoryPath);
        var pathBytes = new byte[utf8Length + 1];
        _strictUtf8.GetBytes(directoryPath, 0, directoryPath.Length, pathBytes, 0);

        var fd = PosixNative.Open(pathBytes, flags: 0);
        if (fd < 0)
        {
            _directorySyncFailed(_logger, directoryPath, Marshal.GetLastWin32Error(), null);
            return;
        }

        try
        {
            if (PosixNative.Fsync(fd) != 0)
                _directorySyncFailed(_logger, directoryPath, Marshal.GetLastWin32Error(), null);
        }
        finally
        {
            _ = PosixNative.Close(fd);
        }
    }

    private static class PosixNative
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Open(byte[] pathname, int flags);

        [DllImport("libc", EntryPoint = "fsync", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Fsync(int fd);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static extern int Close(int fd);
    }
}
