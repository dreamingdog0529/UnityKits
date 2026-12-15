using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

public sealed class CompressedSaveBackend : IGenerationBackend, IDisposable, IAsyncDisposable
{
    private const byte FormatTag = 0x01;
    private const int HeaderSize = 1 + 4;
    private const int MaxUncompressedLength = 512 * 1024 * 1024;
    private const int MaxInitialCompressionBufferSize = 64 * 1024;
    private const int DecompressChunkSize = 8192;

    private readonly ISaveBackend _inner;
    private readonly CompressionLevel _compressionLevel;
    private readonly object _lifecycleGate = new();
    private Dictionary<string, byte[]>? _writeScratch;
    private int _activeOperations;
    private bool _disposeRequested;
    private bool _cleanupCompleted;
    private TaskCompletionSource<bool>? _drainTcs;

    public CompressedSaveBackend(ISaveBackend inner)
        : this(inner, CompressionLevel.Fastest) { }

    public CompressedSaveBackend(ISaveBackend inner, CompressionLevel compressionLevel)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        if (!Enum.IsDefined(typeof(CompressionLevel), compressionLevel))
            throw new ArgumentOutOfRangeException(nameof(compressionLevel));
        _compressionLevel = compressionLevel;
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
            var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bundle is null)
                return null;

            return DecompressBundle(bundle);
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

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: true);
            var verifiedFallback = verify(fallbackStamp, DecompressBundle(rawBundle));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
            return verifiedFallback;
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
            if (prepare is null)
                throw new ArgumentNullException(nameof(prepare));
            if (verify is null)
                throw new ArgumentNullException(nameof(verify));

            if (_inner is IGenerationBackend generationInner)
            {
                await generationInner
                    .WritePreparedAsync(
                        seal,
                        stamp =>
                        {
                            var prepared = prepare(stamp);
                            if (prepared is null)
                                throw new InvalidOperationException("Prepare callback returned null.");
                            return CompressBundle(prepared);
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

            var fallbackStamp = new SaveStamp(slot: null, generation: 0, legacy: false, isSealed: seal);
            var preparedFallback = prepare(fallbackStamp);
            if (preparedFallback is null)
                throw new InvalidOperationException("Prepare callback returned null.");
            var compressed = CompressBundle(preparedFallback);
            await _inner.WriteAsync(compressed, cancellationToken).ConfigureAwait(false);
            var verifiedFallback = verify(fallbackStamp, DecompressBundle(compressed));
            if (verifiedFallback is null)
                throw new InvalidOperationException("Verify callback returned null.");
        }
        finally
        {
            await ExitOperationAsync().ConfigureAwait(false);
        }
    }

    private void EnterOperation()
    {
        lock (_lifecycleGate)
        {
            if (_disposeRequested)
                throw new ObjectDisposedException(nameof(CompressedSaveBackend));
            _activeOperations++;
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

    private void CleanupResourcesSync()
    {
        Interlocked.Exchange(ref _writeScratch, null);
        (_inner as IDisposable)?.Dispose();
    }

    private async ValueTask CleanupResourcesAsync()
    {
        Interlocked.Exchange(ref _writeScratch, null);
        if (_inner is IAsyncDisposable asyncInner)
        {
            await asyncInner.DisposeAsync().ConfigureAwait(false);
            return;
        }

        (_inner as IDisposable)?.Dispose();
    }

    private SaveBundle CompressBundle(SaveBundle bundle)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count, StringComparer.Ordinal);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = Compress(pair.Value);
        return new SaveBundle(bundle.FormatVersion, documents);
    }

    private static SaveBundle DecompressBundle(SaveBundle bundle)
    {
        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count, StringComparer.Ordinal);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = Decompress(pair.Key, pair.Value);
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

    internal static byte[] Decompress(string documentKey, byte[] payload)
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
