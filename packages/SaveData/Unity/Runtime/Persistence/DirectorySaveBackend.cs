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

public sealed class DirectorySaveBackend : IGenerationBackend
{
    private const string PointerFileName = "current.bin";
    private const string LockFileName = ".lock";
    private const string GenerationsDirectoryName = "generations";
    private const string V2Prefix = "v2-";
    private const string LegacyPrefix = "gen-";
    private const string StagingPrefix = ".staging-";
    private const int PhysicalHeaderMagic = unchecked((int)0x80534456);
    private const int PhysicalLayoutVersion = 2;
    private const int PhysicalHeaderSize = sizeof(int) + sizeof(int) + sizeof(byte);
    private const byte FlagSealed = 1;
    private const long MaxManifestBytes = 16L * 1024 * 1024;
    private const long MaxDocumentBytes = 512L * 1024 * 1024;
    private const int MaxStackKeys = 64;

    private static readonly TimeSpan _defaultLockTimeout = TimeSpan.FromSeconds(5);
    private static readonly UTF8Encoding _strictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    private readonly string _root;
    private readonly string _fullRoot;
    private readonly SemaphoreSlim _gate;
    private readonly ILogger<DirectorySaveBackend> _logger;
    private readonly TimeSpan _lockTimeout;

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

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _rootGates = new(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal
    );

    public DirectorySaveBackend(string rootDirectory, ILogger<DirectorySaveBackend>? logger = null)
        : this(rootDirectory, logger, _defaultLockTimeout) { }

    internal DirectorySaveBackend(string rootDirectory, ILogger<DirectorySaveBackend>? logger, TimeSpan lockTimeout)
    {
        _root = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
        _logger = logger ?? NullLogger<DirectorySaveBackend>.Instance;
        _fullRoot = NormalizeRootPath(Path.GetFullPath(_root));
        _gate = _rootGates.GetOrAdd(_fullRoot, static _ => new SemaphoreSlim(1, 1));
        _lockTimeout = lockTimeout < TimeSpan.Zero ? TimeSpan.Zero : lockTimeout;
    }

    public string RootDirectory => _root;

    internal ILogger<DirectorySaveBackend> Logger => _logger;

    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
        ReadWithLockAsync(verify: null, cancellationToken);

    public ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        if (verify is null)
            throw new ArgumentNullException(nameof(verify));

        return ReadWithLockAsync(verify, cancellationToken);
    }

    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        return WriteWithLockAsync(seal: false, prepare: _ => bundle, verify: null, cancellationToken);
    }

    public ValueTask WritePreparedAsync(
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

        return WriteWithLockAsync(seal, prepare, verify, cancellationToken);
    }

    private async ValueTask<SaveBundle?> ReadWithLockAsync(
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Directory.Exists(_fullRoot))
                return null;

            using var lockStream = await AcquireLockFileAsync(cancellationToken).ConfigureAwait(false);
            return await ReadCoreAsync(verify, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask WriteWithLockAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_fullRoot);
            using var lockStream = await AcquireLockFileAsync(cancellationToken).ConfigureAwait(false);
            await WriteCoreAsync(seal, prepare, verify, cancellationToken).ConfigureAwait(false);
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

    private static string NormalizeRootPath(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        if (string.Equals(fullPath, root, StringComparison.Ordinal))
            return fullPath;
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static string DocumentFilePath(string rootDirectory, string key)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));

        var fullRoot = NormalizeRootPath(Path.GetFullPath(rootDirectory));
        var pointer = TryReadPointerAt(fullRoot);
        var generationsDir = Path.Combine(fullRoot, GenerationsDirectoryName);

        if (pointer is { } current)
        {
            var v2Name = V2Prefix + current.ToString(CultureInfo.InvariantCulture);
            if (Directory.Exists(Path.Combine(generationsDir, v2Name)))
                return Path.Combine(rootDirectory, GenerationsDirectoryName, v2Name, "docs", ToHashedFileName(key));
        }

        var latestV2 = ScanV2GenerationsDescendingAt(fullRoot);
        if (latestV2.Count > 0)
        {
            var v2Name = V2Prefix + latestV2[0].ToString(CultureInfo.InvariantCulture);
            return Path.Combine(rootDirectory, GenerationsDirectoryName, v2Name, "docs", ToHashedFileName(key));
        }

        if (pointer is { } legacyCurrent)
        {
            return Path.Combine(
                rootDirectory,
                GenerationsDirectoryName,
                LegacyPrefix + legacyCurrent.ToString(CultureInfo.InvariantCulture),
                "docs",
                ToFileName(key)
            );
        }

        return Path.Combine(rootDirectory, "docs", ToFileName(key));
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
        Span<byte> hash = stackalloc byte[32];
        using (var sha256 = SHA256.Create())
        {
            if (!sha256.TryComputeHash(utf8Key, hash, out var written) || written != 32)
                throw new InvalidOperationException("Failed to compute SHA-256 hash.");
        }

        Span<char> chars = stackalloc char[70];
        chars[0] = 'd';
        chars[1] = '-';
        const string hex = "0123456789abcdef";
        for (var i = 0; i < 32; i++)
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

    internal static (int FormatVersion, string[] Keys, bool IsSealed) ParseV2Manifest(ReadOnlySpan<byte> data)
    {
        if (data.Length < PhysicalHeaderSize)
            throw new EndOfStreamException("Manifest ended unexpectedly in physical header.");

        var magic = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(0, sizeof(int)));
        if (magic != PhysicalHeaderMagic)
            throw new InvalidDataException("Manifest physical header magic is invalid.");

        var layoutVersion = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(sizeof(int), sizeof(int)));
        if (layoutVersion != PhysicalLayoutVersion)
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
        var (formatVersion, keys) = ParseManifest(data.Slice(PhysicalHeaderSize));
        return (formatVersion, keys, isSealed);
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

    private async ValueTask<SaveBundle?> ReadCoreAsync(
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        Exception? firstFailure = null;
        Exception? firstVerifyFailure = null;
        var sawSealed = false;

        var v2Generations = ScanV2GenerationsDescendingAt(_fullRoot);
        foreach (var generation in v2Generations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = V2GenerationDirectory(generation);
            SaveBundle bundle;
            bool isSealed;
            try
            {
                (bundle, isSealed) = await ReadV2BundleFromDirectoryAsync(dir, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                if (TryPeekV2Sealed(dir))
                    sawSealed = true;
                _generationReadFailed(_logger, generation, ex);
                firstFailure ??= ex;
                continue;
            }

            if (isSealed)
                sawSealed = true;

            if (sawSealed && !isSealed)
                continue;

            if (verify is null)
                return bundle;

            var stamp = new SaveStamp(slot: null, generation: generation, legacy: false, isSealed: isSealed);
            try
            {
                var verified = verify(stamp, bundle);
                if (verified is null)
                    throw new InvalidOperationException("Verify callback returned null.");
                return verified;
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
                _generationReadFailed(_logger, generation, ex);
                firstVerifyFailure ??= ex;
                firstFailure ??= ex;
            }
        }

        if (firstVerifyFailure is not null)
            ExceptionDispatchInfo.Capture(firstVerifyFailure).Throw();

        if (sawSealed && firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();

        var pointer = TryReadPointerAt(_fullRoot);
        var legacyCandidates = new List<long>();
        if (pointer is { } current)
        {
            legacyCandidates.Add(current);
            if (current > 1)
                legacyCandidates.Add(current - 1);
        }
        else
        {
            legacyCandidates.AddRange(ScanLegacyGenerationsDescendingAt(_fullRoot));
        }

        foreach (var generation in legacyCandidates)
        {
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
                firstFailure ??= ex;
                continue;
            }

            if (verify is null)
                return bundle;

            var stamp = new SaveStamp(slot: null, generation: generation, legacy: true, isSealed: false);
            var verified = verify(stamp, bundle);
            if (verified is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return verified;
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
                if (verify is null)
                    return legacyBundle;

                var stamp = new SaveStamp(slot: null, generation: 0, legacy: true, isSealed: false);
                var verified = verify(stamp, legacyBundle);
                if (verified is null)
                    throw new InvalidOperationException("Verify callback returned null.");
                return verified;
            }
        }

        if (firstFailure is not null)
            ExceptionDispatchInfo.Capture(firstFailure).Throw();

        return null;
    }

    private async ValueTask WriteCoreAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!seal && IsRootSealed())
        {
            throw new InvalidOperationException("Cannot overwrite a sealed save root with an unsealed write.");
        }

        var maxExisting = ScanMaxCanonicalGeneration();
        if (maxExisting == long.MaxValue)
            throw new OverflowException("Save generation number has reached long.MaxValue.");
        var next = checked(maxExisting + 1);

        var existingV2 = ScanV2GenerationsDescendingAt(_fullRoot);
        var hadExistingV2 = existingV2.Count > 0;
        var verifiedBackupGen = await FindVerifiedBackupGenerationAsync(existingV2, verify, cancellationToken)
            .ConfigureAwait(false);

        var stamp = new SaveStamp(slot: null, generation: next, legacy: false, isSealed: seal);
        var bundle = prepare(stamp) ?? throw new InvalidOperationException("Prepare callback returned null.");

        if (bundle.FormatVersion < 0)
            throw new InvalidDataException("Bundle format version is negative.");

        var count = bundle.Documents.Count;
        var keys = count == 0 ? Array.Empty<string>() : new string[count];
        var payloads = count == 0 ? Array.Empty<byte[]>() : new byte[count][];
        var physicalNames = count == 0 ? Array.Empty<string>() : new string[count];
        var seenKeys = count > 1 ? new HashSet<string>(count, StringComparer.Ordinal) : null;
        var seenFiles = count > 1 ? new HashSet<string>(count, StringComparer.OrdinalIgnoreCase) : null;

        long manifestLength = checked((long)PhysicalHeaderSize + sizeof(int) + sizeof(int));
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
            manifestLength = checked(manifestLength + sizeof(int) + keyUtf8.Length);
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

        var manifestBytes = BuildV2Manifest(bundle.FormatVersion, keys, seal);
        cancellationToken.ThrowIfCancellationRequested();

        var generationsDir = Path.Combine(_fullRoot, GenerationsDirectoryName);
        Directory.CreateDirectory(generationsDir);
        var stagingDir = Path.Combine(generationsDir, StagingPrefix + Guid.NewGuid().ToString("N"));
        var stagingDocs = Path.Combine(stagingDir, "docs");
        Directory.CreateDirectory(stagingDocs);

        var published = false;
        try
        {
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
            {
                var verified = verify(stamp, readBackBundle);
                if (verified is null)
                    throw new InvalidOperationException("Verify callback returned null.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var targetDir = V2GenerationDirectory(next);
            if (Directory.Exists(targetDir))
                throw new IOException($"Target generation directory '{targetDir}' already exists.");

            Directory.Move(stagingDir, targetDir);
            published = true;
        }
        catch
        {
            if (!published)
            {
                try
                {
                    if (Directory.Exists(stagingDir))
                        Directory.Delete(stagingDir, recursive: true);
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

            throw;
        }

        TrySwitchPointer(next);

        if (!hadExistingV2 || verifiedBackupGen.HasValue)
            CleanupOldGenerations(
                keepNew: next,
                keepBackup: verifiedBackupGen,
                canDeleteLegacy: verifiedBackupGen.HasValue
            );
    }

    private async ValueTask<long?> FindVerifiedBackupGenerationAsync(
        List<long> existingV2,
        Func<SaveStamp, SaveBundle, SaveBundle>? verify,
        CancellationToken cancellationToken
    )
    {
        foreach (var generation in existingV2)
        {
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
                    var verified = verify(stamp, bundle);
                    if (verified is null)
                        continue;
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

    private bool IsRootSealed()
    {
        var v2Generations = ScanV2GenerationsDescendingAt(_fullRoot);
        foreach (var generation in v2Generations)
        {
            if (TryPeekV2Sealed(V2GenerationDirectory(generation)))
                return true;
        }

        return false;
    }

    private static bool TryPeekV2Sealed(string directory)
    {
        var manifestPath = Path.Combine(directory, "manifest.bin");
        if (!File.Exists(manifestPath))
            return false;

        try
        {
            Span<byte> header = stackalloc byte[PhysicalHeaderSize];
            using var stream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: PhysicalHeaderSize
            );
            var totalRead = 0;
            while (totalRead < PhysicalHeaderSize)
            {
                var read = stream.Read(header.Slice(totalRead));
                if (read == 0)
                    return false;
                totalRead += read;
            }

            var magic = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(0, sizeof(int)));
            if (magic != PhysicalHeaderMagic)
                return false;

            var layoutVersion = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(sizeof(int), sizeof(int)));
            if (layoutVersion != PhysicalLayoutVersion)
                return false;

            return (header[sizeof(int) + sizeof(int)] & FlagSealed) != 0;
        }
        catch (IOException)
        {
            return false;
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
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _pointerUpdateFailed(_logger, ex);
            try
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            catch (IOException cleanupEx)
            {
                _cleanupFailed(_logger, cleanupEx);
            }
            catch (UnauthorizedAccessException cleanupEx)
            {
                _cleanupFailed(_logger, cleanupEx);
            }
        }
    }

    private static long? TryReadPointerAt(string fullRoot)
    {
        var pointerPath = Path.Combine(fullRoot, PointerFileName);
        if (!File.Exists(pointerPath))
            return null;

        try
        {
            var bytes = File.ReadAllBytes(pointerPath);
            if (bytes.Length != sizeof(long))
                return null;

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

    private void CleanupOldGenerations(long keepNew, long? keepBackup, bool canDeleteLegacy)
    {
        foreach (var generation in ScanV2GenerationsDescendingAt(_fullRoot))
        {
            if (generation == keepNew || generation == keepBackup)
                continue;

            TryDeleteDirectory(V2GenerationDirectory(generation));
        }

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

        if (canDeleteLegacy)
        {
            foreach (var generation in ScanLegacyGenerationsDescendingAt(_fullRoot))
                TryDeleteDirectory(LegacyGenerationDirectory(generation));

            TryDeleteFile(Path.Combine(_fullRoot, "manifest.bin"));
            TryDeleteDirectory(Path.Combine(_fullRoot, "docs"));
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

        var (manifestBuffer, manifestLength) = await ReadPooledAsync(manifestPath, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            (formatVersion, keys, isSealed) = ParseV2Manifest(manifestBuffer.AsSpan(0, manifestLength));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifestBuffer);
        }

        var readTasks = new Task<byte[]>[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            var path = Path.Combine(directory, "docs", ToHashedFileName(keys[i]));
            if (!File.Exists(path))
                throw new InvalidDataException($"Manifest lists document '{keys[i]}' but file '{path}' is missing.");

            readTasks[i] = ReadAllBytesAsync(path, cancellationToken).AsTask();
        }

        await Task.WhenAll(readTasks).ConfigureAwait(false);

        var documents = new Dictionary<string, byte[]>(keys.Length, StringComparer.Ordinal);
        for (var i = 0; i < keys.Length; i++)
            documents[keys[i]] = readTasks[i].Result;

        return (new SaveBundle(formatVersion, documents), isSealed);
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

        var readTasks = new Task<byte[]>[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            var path = Path.Combine(directory, "docs", ToFileName(keys[i]));
            if (!File.Exists(path))
                throw new InvalidDataException($"Manifest lists document '{keys[i]}' but file '{path}' is missing.");

            readTasks[i] = ReadAllBytesAsync(path, cancellationToken).AsTask();
        }

        await Task.WhenAll(readTasks).ConfigureAwait(false);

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
            Array.Resize(ref buffer, totalRead);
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
}
