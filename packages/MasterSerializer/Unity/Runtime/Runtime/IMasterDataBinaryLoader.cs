using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.MasterSerializer
{
    /// <summary>
    /// マスタデータの生バイナリを非同期に読み込むための継ぎ目インターフェース。
    /// </summary>
    public interface IMasterDataBinaryLoader
    {
        ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// メモリ上の固定バイト配列を返す Pure C# ローダ。テストや埋め込みバイナリ向け。
    /// </summary>
    public sealed class InMemoryMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        private readonly byte[] _bytes;

        public InMemoryMasterDataBinaryLoader(byte[] bytes)
        {
            _bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        }

        public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new ValueTask<byte[]>(_bytes);
        }
    }

    /// <summary>
    /// デリゲートでバイナリ読み込みを委譲する Pure C# ローダ。
    /// </summary>
    public sealed class DelegateMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        private readonly Func<string, CancellationToken, ValueTask<byte[]>> _loader;

        public DelegateMasterDataBinaryLoader(Func<string, CancellationToken, ValueTask<byte[]>> loader)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
        }

        public ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new ArgumentException("Key must not be empty or whitespace.", nameof(key));
            }

            return _loader(key, cancellationToken);
        }
    }

    /// <summary>
    /// ファイルシステムから非同期にバイナリを読み込む Pure C# ローダ。
    /// </summary>
    public sealed class FileMasterDataBinaryLoader : IMasterDataBinaryLoader
    {
        private readonly string? _fixedPath;

        public FileMasterDataBinaryLoader(string? fixedPath = null)
        {
            _fixedPath = string.IsNullOrWhiteSpace(fixedPath) ? null : fixedPath;
        }

        public async ValueTask<byte[]> LoadAsync(string key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = _fixedPath ?? key;
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("File path must not be empty or whitespace.", nameof(key));
            }

            if (!File.Exists(path))
            {
                throw new MasterDataLoadException($"Master data file was not found at '{path}'.");
            }

            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true
            );

            var length = stream.Length;
            if (length > int.MaxValue)
            {
                throw new MasterDataLoadException($"Master data file '{path}' exceeds maximum supported size.");
            }

            var buffer = new byte[(int)length];
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await stream
                    .ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), cancellationToken)
                    .ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                offset += read;
            }

            if (offset != buffer.Length)
            {
                Array.Resize(ref buffer, offset);
            }

            return buffer;
        }
    }
}
