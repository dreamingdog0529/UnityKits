using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

public sealed class CompressedSaveBackend
    : IVersionedGenerationBackend,
        ISaveBackendCapabilities,
        IDisposable,
        IAsyncDisposable
{
    private const byte FormatTag = 0x01;
    private const int HeaderSize = 1 + 4;
    private const int MaxUncompressedLength = 512 * 1024 * 1024;
    internal const long MaxTotalUncompressedBytes = MaxUncompressedLength;
    private const int MaxInitialCompressionBufferSize = 64 * 1024;
    private const int DecompressChunkSize = 8192;

    private readonly ISaveBackend _inner;
    private readonly CompressionLevel _compressionLevel;
    private readonly DecoratorLifecycle _lifecycle;
    private Dictionary<string, byte[]>? _writeScratch;

    public CompressedSaveBackend(ISaveBackend inner)
        : this(inner, CompressionLevel.Fastest) { }

    public CompressedSaveBackend(ISaveBackend inner, CompressionLevel compressionLevel)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (!Enum.IsDefined(typeof(CompressionLevel), compressionLevel))
            throw new ArgumentOutOfRangeException(nameof(compressionLevel));
        _compressionLevel = compressionLevel;
        _lifecycle = new DecoratorLifecycle(nameof(CompressedSaveBackend), _inner, () =>
            Interlocked.Exchange(ref _writeScratch, null)
        );
    }

    bool ISaveBackendCapabilities.SupportsGeneration => SaveBackendCapabilities.SupportsGeneration(_inner);

    bool ISaveBackendCapabilities.SupportsVersioning => SaveBackendCapabilities.SupportsVersioning(_inner);

    bool ISaveBackendCapabilities.RequiresSealedWrites => SaveBackendCapabilities.RequiresSealedWrites(_inner);

    ISaveBackend? ISaveBackendCapabilities.InnerBackend => _inner;

    public void Dispose() => _lifecycle.Dispose();

    public ValueTask DisposeAsync() => _lifecycle.DisposeAsync();

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        _lifecycle.EnterOperation();
        try
        {
            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                return await ((IGenerationBackend)_inner)
                    .ReadVerifiedAsync((_, bundle) => DecompressBundle(bundle), cancellationToken)
                    .ConfigureAwait(false);
            }

            var rawBundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (rawBundle is null)
                return null;

            return DecompressBundle(rawBundle);
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default)
    {
        _lifecycle.EnterOperation();
        try
        {
            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                if (_inner is IVersionedGenerationBackend versionedGenerationInner)
                {
                    return await versionedGenerationInner
                        .ReadVerifiedDetailedAsync((_, bundle) => DecompressBundle(bundle), cancellationToken)
                        .ConfigureAwait(false);
                }

                SaveStamp lastStamp = default;
                var verifiedBundle = await ((IGenerationBackend)_inner)
                    .ReadVerifiedAsync(
                        (stamp, bundle) =>
                        {
                            lastStamp = stamp;
                            return DecompressBundle(bundle);
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return verifiedBundle is null
                    ? SaveReadResult.NotFound
                    : SaveReadResult.Loaded(verifiedBundle, lastStamp);
            }

            if (SaveBackendCapabilities.SupportsVersioning(_inner) && _inner is IVersionedSaveBackend versionedInner)
            {
                var innerResult = await versionedInner.ReadDetailedAsync(cancellationToken).ConfigureAwait(false);
                if (!innerResult.Found)
                    return innerResult;

                return new SaveReadResult(
                    innerResult.Outcome,
                    DecompressBundle(innerResult.Bundle!),
                    innerResult.Metadata
                );
            }

            var rawBundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (rawBundle is null)
                return SaveReadResult.NotFound;

            return SaveReadResult.Loaded(
                DecompressBundle(rawBundle),
                new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false)
            );
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        _lifecycle.EnterOperation();
        try
        {
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                return await ((IGenerationBackend)_inner)
                    .ReadVerifiedAsync(
                        (stamp, bundle) =>
                        {
                            var decompressed = DecompressBundle(bundle);
                            var verified = verify(stamp, decompressed);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            var rawBundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (rawBundle is null)
                return null;

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false);
            var verifiedFallback = verify(fallbackStamp, DecompressBundle(rawBundle));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return verifiedFallback;
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        _lifecycle.EnterOperation();
        try
        {
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                if (_inner is IVersionedGenerationBackend versionedGenerationInner)
                {
                    return await versionedGenerationInner
                        .ReadVerifiedDetailedAsync(
                            (stamp, bundle) =>
                            {
                                var decompressed = DecompressBundle(bundle);
                                var verified = verify(stamp, decompressed);
                                if (verified is null)
                                    throw new InvalidOperationException("Verify callback returned null.");
                                return verified;
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                SaveStamp lastStamp = default;
                var verifiedBundle = await ((IGenerationBackend)_inner)
                    .ReadVerifiedAsync(
                        (stamp, bundle) =>
                        {
                            lastStamp = stamp;
                            var decompressed = DecompressBundle(bundle);
                            var verified = verify(stamp, decompressed);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return verifiedBundle is null
                    ? SaveReadResult.NotFound
                    : SaveReadResult.Loaded(verifiedBundle, lastStamp);
            }

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false);
            if (SaveBackendCapabilities.SupportsVersioning(_inner) && _inner is IVersionedSaveBackend versionedInner)
            {
                var innerResult = await versionedInner.ReadDetailedAsync(cancellationToken).ConfigureAwait(false);
                if (!innerResult.Found)
                    return innerResult;

                var effectiveStamp = innerResult.Metadata?.Stamp ?? fallbackStamp;
                var verifiedVersioned = verify(effectiveStamp, DecompressBundle(innerResult.Bundle!));
                if (verifiedVersioned is null)
                    throw new InvalidOperationException("Verify callback returned null.");
                return new SaveReadResult(innerResult.Outcome, verifiedVersioned, innerResult.Metadata);
            }

            var rawBundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (rawBundle is null)
                return SaveReadResult.NotFound;

            var verifiedFallback = verify(fallbackStamp, DecompressBundle(rawBundle));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return SaveReadResult.Loaded(verifiedFallback, fallbackStamp);
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        _lifecycle.EnterOperation();
        try
        {
            if (bundle is null)
                throw new ArgumentNullException(nameof(bundle));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                await ((IGenerationBackend)_inner)
                    .WritePreparedAsync(
                        seal: SaveBackendCapabilities.RequiresSealedWrites(_inner),
                        _ => CompressBundle(bundle, cancellationToken),
                        (_, written) => DecompressBundle(written),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            var documents = Interlocked.Exchange(ref _writeScratch, null)
                ?? new Dictionary<string, byte[]>(bundle.Documents.Count, StringComparer.Ordinal);
            foreach (var pair in bundle.Documents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                documents[pair.Key] = Compress(pair.Value);
            }

            await _inner
                .WriteAsync(new SaveBundle(bundle.FormatVersion, documents), cancellationToken)
                .ConfigureAwait(false);

            documents.Clear();
            Volatile.Write(ref _writeScratch, documents);
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    )
    {
        _lifecycle.EnterOperation();
        try
        {
            if (bundle is null)
                throw new ArgumentNullException(nameof(bundle));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                if (_inner is IVersionedGenerationBackend versionedGenerationInner)
                {
                    return await versionedGenerationInner
                        .WritePreparedConditionalAsync(
                            seal: SaveBackendCapabilities.RequiresSealedWrites(_inner),
                            expectedGeneration,
                            _ => CompressBundle(bundle, cancellationToken),
                            (_, written) => DecompressBundle(written),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                if (expectedGeneration.HasValue)
                    throw new NotSupportedException("Inner backend does not support conditional generation writes.");

                SaveStamp lastStamp = default;
                await ((IGenerationBackend)_inner)
                    .WritePreparedAsync(
                        seal: SaveBackendCapabilities.RequiresSealedWrites(_inner),
                        stamp =>
                        {
                            lastStamp = stamp;
                            return CompressBundle(bundle, cancellationToken);
                        },
                        (_, written) => DecompressBundle(written),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return new SaveWriteResult(lastStamp);
            }

            if (SaveBackendCapabilities.SupportsVersioning(_inner) && _inner is IVersionedSaveBackend versionedInner)
            {
                var compressed = CompressBundle(bundle, cancellationToken);
                return await versionedInner
                    .WriteConditionalAsync(compressed, expectedGeneration, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (expectedGeneration.HasValue)
                throw new NotSupportedException("Inner backend does not support conditional generation writes.");

            var compressedFallback = CompressBundle(bundle, cancellationToken);
            await _inner.WriteAsync(compressedFallback, cancellationToken).ConfigureAwait(false);
            return new SaveWriteResult(new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false));
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        _lifecycle.EnterOperation();
        try
        {
            if (prepare is null)
                throw new ArgumentNullException(nameof(prepare));
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                await ((IGenerationBackend)_inner)
                    .WritePreparedAsync(
                        seal,
                        stamp =>
                        {
                            var prepared = prepare(stamp);
                            if (prepared is null)
                                throw new InvalidOperationException("Prepare callback returned null.");
                            return CompressBundle(prepared, cancellationToken);
                        },
                        (stamp, written) =>
                        {
                            var decompressed = DecompressBundle(written);
                            var verified = verify(stamp, decompressed);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false);
            var preparedFallback = prepare(fallbackStamp);
            if (preparedFallback is null)
                throw new InvalidOperationException("Prepare callback returned null.");
            var compressed = CompressBundle(preparedFallback, cancellationToken);
            await _inner.WriteAsync(compressed, cancellationToken).ConfigureAwait(false);
            var verifiedFallback = verify(fallbackStamp, DecompressBundle(compressed));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        _lifecycle.EnterOperation();
        try
        {
            if (prepare is null)
                throw new ArgumentNullException(nameof(prepare));
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (SaveBackendCapabilities.SupportsGeneration(_inner))
            {
                if (_inner is IVersionedGenerationBackend versionedGenerationInner)
                {
                    return await versionedGenerationInner
                        .WritePreparedConditionalAsync(
                            seal,
                            expectedGeneration,
                            stamp =>
                            {
                                var prepared = prepare(stamp);
                                if (prepared is null)
                                    throw new InvalidOperationException("Prepare callback returned null.");
                                return CompressBundle(prepared, cancellationToken);
                            },
                            (stamp, written) =>
                            {
                                var decompressed = DecompressBundle(written);
                                var verified = verify(stamp, decompressed);
                                if (verified is null)
                                    throw new InvalidOperationException("Verify callback returned null.");
                                return verified;
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                if (expectedGeneration.HasValue)
                    throw new NotSupportedException("Inner backend does not support conditional generation writes.");

                SaveStamp lastStamp = default;
                await ((IGenerationBackend)_inner)
                    .WritePreparedAsync(
                        seal,
                        stamp =>
                        {
                            lastStamp = stamp;
                            var prepared = prepare(stamp);
                            if (prepared is null)
                                throw new InvalidOperationException("Prepare callback returned null.");
                            return CompressBundle(prepared, cancellationToken);
                        },
                        (stamp, written) =>
                        {
                            var decompressed = DecompressBundle(written);
                            var verified = verify(stamp, decompressed);
                            if (verified is null)
                                throw new InvalidOperationException("Verify callback returned null.");
                            return verified;
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                return new SaveWriteResult(lastStamp);
            }

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: false);
            var preparedFallback = prepare(fallbackStamp);
            if (preparedFallback is null)
                throw new InvalidOperationException("Prepare callback returned null.");
            var compressed = CompressBundle(preparedFallback, cancellationToken);

            SaveWriteResult writeResult;
            if (SaveBackendCapabilities.SupportsVersioning(_inner) && _inner is IVersionedSaveBackend versionedInner)
            {
                writeResult = await versionedInner
                    .WriteConditionalAsync(compressed, expectedGeneration, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                if (expectedGeneration.HasValue)
                    throw new NotSupportedException("Inner backend does not support conditional generation writes.");

                await _inner.WriteAsync(compressed, cancellationToken).ConfigureAwait(false);
                writeResult = new SaveWriteResult(fallbackStamp);
            }

            var verifiedFallback = verify(fallbackStamp, DecompressBundle(compressed));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return writeResult;
        }
        finally
        {
            await _lifecycle.ExitOperationAsync().ConfigureAwait(false);
        }
    }

    private SaveBundle CompressBundle(SaveBundle bundle, CancellationToken cancellationToken)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count, StringComparer.Ordinal);
        foreach (var pair in bundle.Documents)
        {
            cancellationToken.ThrowIfCancellationRequested();
            documents[pair.Key] = Compress(pair.Value);
        }
        return new SaveBundle(bundle.FormatVersion, documents);
    }

    private static SaveBundle DecompressBundle(SaveBundle bundle)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count, StringComparer.Ordinal);
        var remainingBudget = MaxTotalUncompressedBytes;
        foreach (var pair in bundle.Documents)
        {
            var decompressed = Decompress(pair.Key, pair.Value, remainingBudget);
            remainingBudget -= decompressed.LongLength;
            documents[pair.Key] = decompressed;
        }
        return new SaveBundle(bundle.FormatVersion, documents);
    }

    internal byte[] Compress(byte[] plaintext)
    {
        if (plaintext is null)
            throw new ArgumentNullException(nameof(plaintext));
        if ((uint)plaintext.Length > MaxUncompressedLength)
            throw new ArgumentOutOfRangeException(
                nameof(plaintext),
                plaintext.Length,
                $"Plaintext length must be between 0 and {MaxUncompressedLength} bytes."
            );

        if (plaintext.Length == 0)
        {
            var empty = new byte[HeaderSize];
            empty[0] = FormatTag;
            return empty;
        }

        using var output = new PooledWriteStream(InitialCompressionBufferSize(plaintext.Length));
        output.WriteByte(FormatTag);
        Span<byte> lengthBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(lengthBytes, (uint)plaintext.Length);
        output.Write(lengthBytes);

        using (var deflate = new DeflateStream(output, _compressionLevel, leaveOpen: true))
            deflate.Write(plaintext, 0, plaintext.Length);

        return output.ToArray();
    }

    internal static byte[] Decompress(string documentKey, byte[] payload) =>
        Decompress(documentKey, payload, MaxUncompressedLength);

    internal static byte[] Decompress(string documentKey, byte[] payload, long maxAllowedBytes)
    {
        if (payload is null)
            throw new ArgumentNullException(nameof(payload));
        if (payload.Length < HeaderSize)
            throw new InvalidDataException(
                $"Compressed document '{documentKey}' payload is too short ({payload.Length} bytes, minimum {HeaderSize})."
            );
        if (payload[0] != FormatTag)
            throw new InvalidDataException(
                $"Compressed document '{documentKey}' has an unrecognized format tag (0x{payload[0]:X2})."
            );

        var uncompressedLength = BinaryPrimitives.ReadUInt32LittleEndian(payload.AsSpan(1, 4));
        if (uncompressedLength > MaxUncompressedLength)
            throw new InvalidDataException(
                $"Compressed document '{documentKey}' claims an uncompressed length of {uncompressedLength} bytes, which exceeds the {MaxUncompressedLength}-byte safety cap."
            );
        if (uncompressedLength > maxAllowedBytes)
            throw new InvalidDataException(
                $"Compressed document '{documentKey}' claims an uncompressed length of {uncompressedLength} bytes, which exceeds the remaining bundle budget of {maxAllowedBytes} bytes."
            );

        if (uncompressedLength == 0)
        {
            if (payload.Length != HeaderSize)
                throw new InvalidDataException(
                    $"Compressed document '{documentKey}' has uncompressed length 0 but carries {payload.Length - HeaderSize} trailing bytes."
                );
            return Array.Empty<byte>();
        }

        using var input = new MemoryStream(payload, HeaderSize, payload.Length - HeaderSize, writable: false);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        var initialCapacity = Math.Min((int)uncompressedLength, MaxInitialCompressionBufferSize);
        using var output = new PooledWriteStream(initialCapacity);
        var chunk = ArrayPool<byte>.Shared.Rent(DecompressChunkSize);
        try
        {
            long totalRead = 0;
            int n;
            while ((n = deflate.Read(chunk, 0, chunk.Length)) > 0)
            {
                totalRead += n;
                if (totalRead > MaxUncompressedLength)
                    throw new InvalidDataException(
                        $"Compressed document '{documentKey}' inflated past the {MaxUncompressedLength}-byte safety cap."
                    );
                if (totalRead > maxAllowedBytes)
                    throw new InvalidDataException(
                        $"Compressed document '{documentKey}' inflated past the remaining bundle budget of {maxAllowedBytes} bytes."
                    );
                if (totalRead > uncompressedLength)
                    throw new InvalidDataException(
                        $"Compressed document '{documentKey}' produced more than the declared {uncompressedLength} uncompressed bytes."
                    );
                output.Write(chunk, 0, n);
            }

            if (totalRead != uncompressedLength)
                throw new InvalidDataException(
                    $"Compressed document '{documentKey}' inflated to {totalRead} bytes, expected {uncompressedLength}."
                );

            return output.ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: false);
        }
    }

    private static int InitialCompressionBufferSize(int plaintextLength)
    {
        var estimatedCompressedLength = Math.Min(plaintextLength, MaxInitialCompressionBufferSize);
        return HeaderSize + Math.Max(estimatedCompressedLength, 16);
    }

    private sealed class PooledWriteStream : Stream
    {
        private byte[] _buffer;
        private int _length;
        private bool _disposed;

        public PooledWriteStream(int initialCapacity)
        {
            _buffer = ArrayPool<byte>.Shared.Rent(initialCapacity);
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_disposed;
        public override long Length => _length;

        public override long Position
        {
            get => _length;
            set => throw new NotSupportedException();
        }

        public byte[] ToArray()
        {
            ThrowIfDisposed();
            var result = new byte[_length];
            Buffer.BlockCopy(_buffer, 0, result, 0, _length);
            return result;
        }

        public override void Flush() => ThrowIfDisposed();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (buffer is null)
                throw new ArgumentNullException(nameof(buffer));
            if ((uint)offset > (uint)buffer.Length || (uint)count > (uint)(buffer.Length - offset))
                throw new ArgumentOutOfRangeException(nameof(offset));

            ThrowIfDisposed();
            EnsureCapacity(count);
            Buffer.BlockCopy(buffer, offset, _buffer, _length, count);
            _length += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ThrowIfDisposed();
            EnsureCapacity(buffer.Length);
            buffer.CopyTo(_buffer.AsSpan(_length));
            _length += buffer.Length;
        }

        public override void WriteByte(byte value)
        {
            ThrowIfDisposed();
            EnsureCapacity(1);
            _buffer[_length++] = value;
        }

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                ArrayPool<byte>.Shared.Return(_buffer, clearArray: false);
                _buffer = Array.Empty<byte>();
                _length = 0;
                _disposed = true;
            }

            base.Dispose(disposing);
        }

        private void EnsureCapacity(int additionalLength)
        {
            var required = _length + additionalLength;
            if ((uint)required <= (uint)_buffer.Length)
                return;

            var newCapacity = Math.Max(required, _buffer.Length * 2);
            var newBuffer = ArrayPool<byte>.Shared.Rent(newCapacity);
            Buffer.BlockCopy(_buffer, 0, newBuffer, 0, _length);
            ArrayPool<byte>.Shared.Return(_buffer, clearArray: false);
            _buffer = newBuffer;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(PooledWriteStream));
        }
    }
}
