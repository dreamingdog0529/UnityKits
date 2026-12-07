using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.SaveData.Persistence;

public sealed class DirectorySaveBackend : ISaveBackend
{
    private const string PointerFileName = "current.bin";
    private const string GenerationsDirectoryName = "generations";
    private const long MaxManifestBytes = 16 * 1024 * 1024;
    private const int MaxStackKeys = 64;

    private readonly string _root;
    private readonly ILogger<DirectorySaveBackend> _logger;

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

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _rootGates = new(StringComparer.Ordinal);

    public DirectorySaveBackend(string rootDirectory, ILogger<DirectorySaveBackend>? logger = null)
    {
        _root = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
        _logger = logger ?? NullLogger<DirectorySaveBackend>.Instance;
    }

    public string RootDirectory => _root;

    internal ILogger<DirectorySaveBackend> Logger => _logger;

    private SemaphoreSlim Gate => _rootGates.GetOrAdd(Path.GetFullPath(_root), static _ => new SemaphoreSlim(1, 1));

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var gate = Gate;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ReadCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        var gate = Gate;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WriteCoreAsync(bundle, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public static string DocumentFilePath(string rootDirectory, string key)
    {
        if (rootDirectory is null)
            throw new ArgumentNullException(nameof(rootDirectory));

        var pointerPath = Path.Combine(rootDirectory, PointerFileName);
        if (File.Exists(pointerPath))
        {
            var bytes = File.ReadAllBytes(pointerPath);
            if (bytes.Length == sizeof(long))
            {
                var generation = BinaryPrimitives.ReadInt64LittleEndian(bytes);
                if (generation >= 1)
                {
                    return Path.Combine(
                        rootDirectory,
                        GenerationsDirectoryName,
                        "gen-" + generation.ToString(CultureInfo.InvariantCulture),
                        "docs",
                        ToFileName(key)
                    );
                }
            }
        }

        return Path.Combine(rootDirectory, "docs", ToFileName(key));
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

        var utf8Bytes = Encoding.UTF8.GetBytes(key);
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

            var totalSize = sizeof(int) + sizeof(int);
            for (var i = 0; i < keys.Length; i++)
            {
                var byteCount = Encoding.UTF8.GetByteCount(keys[i]);
                byteCounts[i] = byteCount;
                totalSize += sizeof(int) + byteCount;
            }

            var result = new byte[totalSize];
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
                var written = Encoding.UTF8.GetBytes(keys[i].AsSpan(), span.Slice(offset, byteCount));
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
        var count = ReadInt32(data, ref offset);
        if (count < 0)
            throw new InvalidDataException("Manifest key count is negative.");
        if ((long)count * sizeof(int) > data.Length - offset)
            throw new InvalidDataException("Manifest key count exceeds remaining manifest bytes.");

        var keys = count == 0 ? Array.Empty<string>() : new string[count];
        for (var i = 0; i < count; i++)
        {
            var byteCount = ReadInt32(data, ref offset);
            if (byteCount < 0)
                throw new InvalidDataException("Manifest key length is negative.");
            if (byteCount > data.Length - offset)
                throw new EndOfStreamException("Manifest is truncated in the middle of a key.");

            keys[i] = Encoding.UTF8.GetString(data.Slice(offset, byteCount));
            offset += byteCount;
        }

        return (formatVersion, keys);
    }

    private async ValueTask<SaveBundle?> ReadCoreAsync(CancellationToken cancellationToken)
    {
        var pointer = TryReadPointer();

        var candidates = new List<long>();
        if (pointer is { } current)
        {
            candidates.Add(current);
            if (current > 1)
                candidates.Add(current - 1);
        }
        else
        {
            candidates.AddRange(ScanGenerationsDescending());
        }

        Exception? firstFailure = null;
        foreach (var generation in candidates)
        {
            try
            {
                return await ReadBundleFromDirectoryAsync(GenerationDirectory(generation), cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _generationReadFailed(_logger, generation, ex);
                firstFailure ??= ex;
            }
        }

        var legacyManifest = Path.Combine(_root, "manifest.bin");
        if (File.Exists(legacyManifest))
        {
            try
            {
                return await ReadBundleFromDirectoryAsync(_root, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _legacyReadFailed(_logger, ex);
                firstFailure ??= ex;
            }
        }

        if (firstFailure is not null)
            throw firstFailure;
        return null;
    }

    private async ValueTask WriteCoreAsync(SaveBundle bundle, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_root);

        var current = TryReadPointer() ?? LatestGeneration() ?? 0;
        var next = current + 1;
        var generationDir = GenerationDirectory(next);
        var generationDocs = Path.Combine(generationDir, "docs");
        if (Directory.Exists(generationDir))
            Directory.Delete(generationDir, recursive: true);
        Directory.CreateDirectory(generationDocs);

        var count = bundle.Documents.Count;
        var keys = new string[count];
        var writeTasks = new Task[count + 1];
        var index = 0;
        foreach (var pair in bundle.Documents)
        {
            keys[index] = pair.Key;
            writeTasks[index] = WriteAllBytesAsync(
                    Path.Combine(generationDocs, ToFileName(pair.Key)),
                    pair.Value,
                    cancellationToken
                )
                .AsTask();
            index++;
        }

        writeTasks[count] = WriteAllBytesAsync(
                Path.Combine(generationDir, "manifest.bin"),
                BuildManifest(bundle.FormatVersion, keys),
                cancellationToken
            )
            .AsTask();

        await Task.WhenAll(writeTasks).ConfigureAwait(false);

        SwitchPointer(next);

        CleanupOldGenerations(keepFrom: next - 1);
    }

    private void SwitchPointer(long generation)
    {
        var pointerPath = Path.Combine(_root, PointerFileName);
        var tempPath = Path.Combine(_root, "current." + Guid.NewGuid().ToString("N") + ".tmp");

        Span<byte> bytes = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, generation);
        using (
            var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 1)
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

    private long? TryReadPointer()
    {
        var pointerPath = Path.Combine(_root, PointerFileName);
        if (!File.Exists(pointerPath))
            return null;

        var bytes = File.ReadAllBytes(pointerPath);
        if (bytes.Length != sizeof(long))
            return null;

        var generation = BinaryPrimitives.ReadInt64LittleEndian(bytes);
        return generation >= 1 ? generation : null;
    }

    private string GenerationDirectory(long generation) =>
        Path.Combine(_root, GenerationsDirectoryName, "gen-" + generation.ToString(CultureInfo.InvariantCulture));

    private long? LatestGeneration()
    {
        var generations = ScanGenerationsDescending();
        return generations.Count > 0 ? generations[0] : null;
    }

    private List<long> ScanGenerationsDescending()
    {
        var result = new List<long>();
        var generationsDir = Path.Combine(_root, GenerationsDirectoryName);
        if (!Directory.Exists(generationsDir))
            return result;

        foreach (var dir in Directory.GetDirectories(generationsDir, "gen-*"))
        {
            var name = Path.GetFileName(dir);
            if (
                long.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var generation)
                && generation >= 1
            )
                result.Add(generation);
        }

        result.Sort(static (a, b) => b.CompareTo(a));
        return result;
    }

    private void CleanupOldGenerations(long keepFrom)
    {
        try
        {
            foreach (var generation in ScanGenerationsDescending())
            {
                if (generation < keepFrom)
                    Directory.Delete(GenerationDirectory(generation), recursive: true);
            }

            var legacyManifest = Path.Combine(_root, "manifest.bin");
            if (File.Exists(legacyManifest))
                File.Delete(legacyManifest);
            var legacyDocs = Path.Combine(_root, "docs");
            if (Directory.Exists(legacyDocs))
                Directory.Delete(legacyDocs, recursive: true);
            var staging = Path.Combine(_root, ".staging");
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);

            foreach (var temp in Directory.GetFiles(_root, "current.*.tmp"))
                File.Delete(temp);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async ValueTask<SaveBundle> ReadBundleFromDirectoryAsync(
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

        var documents = new Dictionary<string, byte[]>(keys.Length);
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
        if (fileLength > MaxManifestBytes)
            throw new InvalidDataException(
                $"Manifest file '{path}' is {fileLength} bytes, which exceeds the {MaxManifestBytes}-byte limit."
            );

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
        var length = (int)stream.Length;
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

    private static async ValueTask WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 4096,
            useAsync: true
        );
        await stream.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }
}
