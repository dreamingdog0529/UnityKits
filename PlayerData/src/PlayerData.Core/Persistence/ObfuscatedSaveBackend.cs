using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using PlayerData.Sessions;

namespace PlayerData.Persistence;

// これはセキュリティ機能ではない。マスクはコンパイル時の定数で外の鍵もなく、目的は普通のエディターで読めなくして気軽な改変を思いとどまらせることだけにある。本当の秘匿性や改ざん検知が必要なときは EncryptedSaveBackend を使う
public sealed class ObfuscatedSaveBackend : ISaveBackend
{
    private static readonly byte[] _mask = { 0x5A, 0xE3, 0x1C, 0x7F, 0x92, 0x08, 0xB6, 0xD4, 0x3E, 0xC1, 0x77, 0x0A, 0xF9, 0x64, 0x2D, 0x8B, 0x11, 0x9C, 0x45, 0xE0, 0x6F, 0x82, 0x1A, 0xD7, 0x53, 0xC8, 0x3F, 0x96, 0x0D, 0xB1, 0x7A, 0x29 };

    private readonly ISaveBackend _inner;

    private Dictionary<string, byte[]>? _writeScratch;

    public ObfuscatedSaveBackend(ISaveBackend inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public async ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var bundle = await _inner.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (bundle is null)
            return null;

        foreach (var pair in bundle.Documents)
            TransformInPlace(pair.Value);

        return bundle;
    }

    public async ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default)
    {
        if (bundle is null)
            throw new ArgumentNullException(nameof(bundle));

        var documents = Interlocked.Exchange(ref _writeScratch, null) ?? new Dictionary<string, byte[]>(bundle.Documents.Count);
        foreach (var pair in bundle.Documents)
            documents[pair.Key] = Transform(pair.Value);

        await _inner.WriteAsync(new SaveBundle(bundle.FormatVersion, documents), cancellationToken).ConfigureAwait(false);

        documents.Clear();
        Volatile.Write(ref _writeScratch, documents);
    }

    // System.Numerics.Vector<T> を意図的に使う。ハードウェア組み込みの型と違い、SIMD が使えない場所ではソフトウェア実装にフォールバックするので、遅くはなっても正しさは保てるため
    private static readonly byte[] _tiledMask = BuildTiledMask();

    private static byte[] BuildTiledMask()
    {
        var tileLength = Lcm(Vector<byte>.Count, _mask.Length);
        var tiled = new byte[tileLength];
        for (var i = 0; i < tileLength; i++)
            tiled[i] = _mask[i % _mask.Length];
        return tiled;
    }

    private static int Lcm(int a, int b) => a / Gcd(a, b) * b;

    private static int Gcd(int a, int b)
    {
        while (b != 0)
            (a, b) = (b, a % b);
        return a;
    }

    internal static unsafe byte[] Transform(byte[] data)
    {
        var length = data.Length;
        var result = new byte[length];
        if (length == 0)
            return result;

        fixed (
            byte* src = data,
                dst = result,
                mask = _tiledMask
        )
            TransformCore(src, dst, length, mask);

        return result;
    }

    internal static unsafe void TransformInPlace(byte[] data)
    {
        if (data.Length == 0)
            return;

        fixed (
            byte* buffer = data,
                mask = _tiledMask
        )
            TransformCore(buffer, buffer, data.Length, mask);
    }

    private static unsafe void TransformCore(byte* src, byte* dst, int length, byte* mask)
    {
        var vectorSize = Vector<byte>.Count;
        var tileLength = _tiledMask.Length;

        var i = 0;
        var maskOffset = 0;
        for (; i + vectorSize <= length; i += vectorSize)
        {
            var dataVector = Unsafe.ReadUnaligned<Vector<byte>>(src + i);
            var maskVector = Unsafe.ReadUnaligned<Vector<byte>>(mask + maskOffset);
            Unsafe.WriteUnaligned(dst + i, dataVector ^ maskVector);
            maskOffset += vectorSize;
            if (maskOffset == tileLength)
                maskOffset = 0;
        }

        for (; i < length; i++)
        {
            dst[i] = (byte)(src[i] ^ mask[maskOffset]);
            if (++maskOffset == tileLength)
                maskOffset = 0;
        }
    }
}
