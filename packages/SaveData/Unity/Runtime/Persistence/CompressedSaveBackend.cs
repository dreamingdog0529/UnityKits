using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SaveData.Persistence;

public sealed class CompressedSaveBackend : ISaveBackend, IDisposable
{
    private const byte FormatTag = 0x01;
    private const int HeaderSize = 1 + 4;
    private const int MaxUncompressedLength = 512 * 1024 * 1024;
    private const int MaxInitialCompressionBufferSize = 64 * 1024;
    private const int DecompressChunkSize = 8192;

    private readonly ISaveBackend _inner;
    private readonly CompressionLevel _compressionLevel;
    private Dictionary<string, byte[]>? _writeScratch;
    private bool _disposed;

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
        if (_disposed)
            return;
        _disposed = true;
        (_inner as IDisposable)?.Dispose();
    }

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (bundle is null)
            return null;

        var documents = new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = Decompress(pair.Key, pair.Value);

        return new SaveBundle(bundle.FormatVersion, documents);
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        var documents = Interlocked.Exchange(ref _writeScratch, null)
            ?? new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = Compress(pair.Value);

        await _inner
            .WriteAsync(new SaveBundle(bundle.FormatVersion, documents), cancellationToken)
            .ConfigureAwait(false);

        documents.Clear();
        Volatile.Write(ref _writeScratch, documents);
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
