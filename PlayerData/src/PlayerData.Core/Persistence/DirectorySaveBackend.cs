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
using PlayerData.Sessions;

namespace PlayerData.Persistence;

// 配置はこうなっています：
//   {root}/current.bin                     現在の世代番号（int64 リトルエンディアン）を指すポインタ
//   {root}/generations/{n}/manifest.bin    世代 n のマニフェスト
//   {root}/generations/{n}/docs/{key}.bin  世代 n の文書
// 書き込みは新しい世代のディレクトリへ丸ごと書き出してから、ポインタを原子的に切り替えます。
// 切り替えが済むまで前の世代には触れませんので、書き込みの途中で失敗・停止しても直前のセーブは
// そのまま残ります。読み込みでは、現在の世代が壊れていたら1つ前の世代へフォールバックします。
// 世代方式より前に書かれた {root}/manifest.bin + {root}/docs/ の配置も、読み込みだけは引き続き
// 扱います（既存のセーブを失わないためです）。次の書き込みで世代方式へ移ります。
public sealed class DirectorySaveBackend : ISaveBackend
{
    private const string PointerFileName = "current.bin";
    private const string GenerationsDirectoryName = "generations";
    private const long MaxManifestBytes = 16 * 1024 * 1024;

    private readonly string _root;

    // 同じルートを指すバックエンド同士で、読み書きが重ならないようにするための門です。
    // インスタンスが違っても（例：自動セーブと手動セーブで別々に作った場合でも）同じルートなら
    // 直列化されます。インスタンスごとのロックでは守れないため、ルートの絶対パスをキーにした
    // 静的な表にしています。エントリはプロセスの間ずっと残りますが、キーはセーブの置き場所の
    // 数だけですので、増え続けることはありません。
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> _rootGates = new(
        StringComparer.Ordinal
    );

    public DirectorySaveBackend(string rootDirectory)
    {
        _root = rootDirectory ?? throw new ArgumentNullException(nameof(rootDirectory));
    }

    private SemaphoreSlim Gate =>
        _rootGates.GetOrAdd(Path.GetFullPath(_root), static _ => new SemaphoreSlim(1, 1));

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

    private async ValueTask<SaveBundle?> ReadCoreAsync(CancellationToken cancellationToken)
    {
        var pointer = TryReadPointer();

        // 候補の世代を、新しい順に並べます。ポインタが読めるときはその世代と1つ前だけが候補です
        // （保持しているのは最大で2世代です）。ポインタ自体が壊れているときは、残っている世代を
        // 新しい順に全部試します。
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
                return await ReadBundleFromDirectoryAsync(
                        GenerationDirectory(generation),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                // 壊れた世代は読み飛ばして、次の候補（前の世代）を試します。失敗の記録は、
                // どの候補も読めなかったときに最初に出たものを投げ直すために残します。
                firstFailure ??= ex;
            }
        }

        // 世代が1つもない（または全部壊れている）ときは、旧配置のセーブを探します。
        var legacyManifest = Path.Combine(_root, "manifest.bin");
        if (File.Exists(legacyManifest))
        {
            try
            {
                return await ReadBundleFromDirectoryAsync(_root, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                firstFailure ??= ex;
            }
        }

        if (firstFailure is not null)
            throw firstFailure;
        return null;
    }

    public async ValueTask WriteAsync(
        SaveBundle bundle,
        CancellationToken cancellationToken = default
    )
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

        // ToFileName はキーごとにちょうど1回だけ計算します。文書の書き込みと manifest の書き込みは
        // すべて同時に発行します。対象のファイルがそれぞれ別ですので、待ち時間は合計ではなく、
        // いちばん遅い1回の書き込み分で済みます。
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

        // 世代が丸ごと書き上がってから、ポインタを原子的に切り替えます。ここが唯一の公開点です：
        // この前で失敗・停止しても、ポインタは前の世代を指したままです。
        SwitchPointer(next);

        CleanupOldGenerations(keepFrom: next - 1);
    }

    // ポインタを temp ファイルへ書いてから、File.Replace / File.Move で原子的に差し替えます。
    // 差し替え自体は同じボリューム内のリネームですので、途中で落ちてもポインタが半端な内容に
    // なることはありません（残るのは temp ファイルだけで、読み込みでは無視されます）。
    private void SwitchPointer(long generation)
    {
        var pointerPath = Path.Combine(_root, PointerFileName);
        var tempPath = Path.Combine(_root, "current." + Guid.NewGuid().ToString("N") + ".tmp");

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
        Path.Combine(
            _root,
            GenerationsDirectoryName,
            "gen-" + generation.ToString(CultureInfo.InvariantCulture)
        );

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
                long.TryParse(
                    name.AsSpan(4),
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var generation
                )
                && generation >= 1
            )
            {
                result.Add(generation);
            }
        }

        result.Sort(static (a, b) => b.CompareTo(a));
        return result;
    }

    // 切り替えが済んだあとの後片付けです。残すのは現在の世代と1つ前（読み込みのフォールバック用）
    // だけで、旧配置のファイルと、切り替え途中で残った temp ファイルもここで消します。
    // 後片付けの失敗で書き込み自体を失敗にはしません（次回の書き込みでまた試します）。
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

        // manifest の byte[] は完全に一時的なもので、ParseManifest に消費されて捨てられます。
        // 下の文書のバイト列とは違うところで、そちらは SaveSession が dirty 追跡のキャッシュとして
        // 保持します（CollectionParticipant / DocumentParticipant の LoadBytes をご覧ください）。
        // プールして安全なのは一時的なバッファだけです：このメソッドを越えて生き残った ArrayPool の
        // 貸し出しがあると、SaveSession がまだ保持している間に、別の Rent() が同じ土台の配列を
        // 関係のないコードへ渡してしまうおそれがあります。
        var (manifestBuffer, manifestLength) = await ReadPooledAsync(
                manifestPath,
                cancellationToken
            )
            .ConfigureAwait(false);
        try
        {
            (formatVersion, keys) = ParseManifest(manifestBuffer.AsSpan(0, manifestLength));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(manifestBuffer);
        }

        // すべてのキーについて存在を先に確認してから、文書の読み取りをまとめて同時に発行します：
        // 各ファイルは独立していますので、読み取り全体の待ち時間は全ファイルの合計ではなく、
        // いちばん遅い1ファイル分で済みます。
        var readTasks = new Task<byte[]>[keys.Length];
        for (var i = 0; i < keys.Length; i++)
        {
            var path = Path.Combine(directory, "docs", ToFileName(keys[i]));
            if (!File.Exists(path))
                throw new InvalidDataException(
                    $"Manifest lists document '{keys[i]}' but file '{path}' is missing."
                );

            readTasks[i] = ReadAllBytesAsync(path, cancellationToken).AsTask();
        }

        await Task.WhenAll(readTasks).ConfigureAwait(false);

        var documents = new Dictionary<string, byte[]>(keys.Length);
        for (var i = 0; i < keys.Length; i++)
            documents[keys[i]] = readTasks[i].Result;

        return new SaveBundle(formatVersion, documents);
    }

    /// <summary>
    /// セーブディレクトリの中にある、1つの文書のファイルのディスク上のパスです。現在の世代の
    /// 配置に従います（世代がない場合は旧配置のパスです）。ツール側が、キーから名前を導き直さなくても
    /// 1つの文書のファイルを見つけられるようにするためのものです。
    /// </summary>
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

    // キーをファイル名へ単射に写すエンコーディングです。安全な文字（英数字と '-' '_'）はそのまま、
    // それ以外は UTF-8 の各バイトを %XX（16進）でエスケープします。'%' 自身もエスケープしますので
    // 衝突しません："a/b" は "a%2Fb"、"a_b" は "a_b"、"Foo.Bar" は "Foo%2EBar" と、すべて別の
    // 名前になります。以前の「安全でない文字を '_' へ置換する」方式は、異なるキーが同じファイル名に
    // 潰れて互いを上書きしていました。
    // きれいなキー（圧倒的に多いケースで、キーはたいてい型名です）は走査だけの高速な経路を通ります。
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

        // キー全体を先に UTF-8 化してから、バイト単位でエスケープします。サロゲートペアも
        // 正しく 4 バイトの並びとして扱えますし、UTF-8 のバイト列は文字列ごとに一意ですので、
        // エスケープ後の名前もキーごとに一意になります（対になっていないサロゲートだけは、
        // UTF-8 化の時点で置換文字 U+FFFD へ寄せられます）。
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

    private static bool IsSafeFileNameChar(char c) =>
        c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_';

    private static char HexDigit(int value) => (char)(value < 10 ? '0' + value : 'A' + value - 10);

    // manifest のバイナリの並び（リトルエンディアン）：
    // int32 formatVersion | int32 keyCount | 繰り返し： int32 utf8Length + utf8 bytes
    //
    // MemoryStream + BinaryWriter を使う形ではなく、大きさを先に決めた1つの byte[] へ fixed
    // ポインター経由で直接組み立てます。その形にしないためのもので、MemoryStream + BinaryWriter
    // では内部バッファのアロケーション（収まるまで伸びるので複数回になることもあります）や、
    // キーごとの Encoding.UTF8.GetBytes(string) の byte[] アロケーション、最後の ms.ToArray() の
    // コピーがかかってしまいます。BinaryPrimitives.WriteInt32LittleEndian を使うことで、ホストの
    // CPU がたまたまリトルエンディアンであることに頼らず、エンコーディングを明示的に
    // リトルエンディアンに保ちます。
    // 各キーのバイト数は1回だけ計算して `byteCounts` に持たせ（MaxStackKeys まではスタック上に、
    // それを超えたらプールから。manifest のキー数はセッションに登録された文書／コレクションの数で、
    // ふつうは handful 程度です）、書き込みの回で使い回します。
    private const int MaxStackKeys = 64;

    internal static unsafe byte[] BuildManifest(int formatVersion, string[] keys)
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
            fixed (byte* basePtr = result)
            {
                var ptr = basePtr;
                BinaryPrimitives.WriteInt32LittleEndian(
                    new Span<byte>(ptr, sizeof(int)),
                    formatVersion
                );
                ptr += sizeof(int);
                BinaryPrimitives.WriteInt32LittleEndian(
                    new Span<byte>(ptr, sizeof(int)),
                    keys.Length
                );
                ptr += sizeof(int);

                for (var i = 0; i < keys.Length; i++)
                {
                    var byteCount = byteCounts[i];
                    BinaryPrimitives.WriteInt32LittleEndian(
                        new Span<byte>(ptr, sizeof(int)),
                        byteCount
                    );
                    ptr += sizeof(int);
                    var written = Encoding.UTF8.GetBytes(
                        keys[i].AsSpan(),
                        new Span<byte>(ptr, byteCount)
                    );
                    if ((uint)written > (uint)byteCount)
                    {
                        throw new InvalidOperationException(
                            "Encoding produced an invalid byte count."
                        );
                    }
                    ptr += written;
                }
            }
            return result;
        }
        finally
        {
            if (rentedByteCounts is not null)
                ArrayPool<int>.Shared.Return(rentedByteCounts);
        }
    }

    internal static unsafe (int FormatVersion, string[] Keys) ParseManifest(ReadOnlySpan<byte> data)
    {
        fixed (byte* basePtr = data)
        {
            var length = (long)data.Length;
            var offset = 0L;

            var formatVersion = ReadInt32(basePtr, length, ref offset);
            var count = ReadInt32(basePtr, length, ref offset);
            if (count < 0)
                throw new InvalidDataException("Manifest key count is negative.");

            // 各キーには最低でも長さの接頭辞（4バイト）が要ります。残りのバイト数からありうる
            // 上限を超える count は、壊れたマニフェストです。ここで弾いておかないと、短い
            // マニフェストが巨大な count を宣言しただけで、巨大な配列の確保に進んでしまいます。
            var remaining = length - offset;
            if (count > remaining / sizeof(int))
                throw new InvalidDataException("Manifest key count exceeds the manifest size.");

            var keys = new string[count];
            for (var i = 0; i < count; i++)
            {
                var len = ReadInt32(basePtr, length, ref offset);
                if (len < 0)
                    throw new InvalidDataException("Manifest key length is negative.");
                if (offset + len > length)
                    throw new EndOfStreamException(
                        "Unexpected end of manifest while reading a key."
                    );
                keys[i] = Encoding.UTF8.GetString(basePtr + offset, len);
                offset += len;
            }
            return (formatVersion, keys);
        }
    }

    // ポインターに触る前に、long の計算で `length` に対する範囲チェックをします。壊れた、あるいは
    // 悪意のある長さの接頭辞があっても、`basePtr + offset` がバッファの外へ出ないようにするためです。
    private static unsafe int ReadInt32(byte* basePtr, long length, ref long offset)
    {
        if (offset + sizeof(int) > length)
            throw new EndOfStreamException("Unexpected end of manifest.");
        var value = BinaryPrimitives.ReadInt32LittleEndian(
            new ReadOnlySpan<byte>(basePtr + offset, sizeof(int))
        );
        offset += sizeof(int);
        return value;
    }

    // bufferSize: 1 にすると FileStream の内部の 4 KB バッファが無効になります（BCL 自身の
    // File.ReadAllBytesAsync / WriteAllBytesAsync も使うやり方です）：ここでの読み取りはすべて、
    // ちょうどの大きさの宛先への全長1回の読み取りで、書き込みもペイロード全体を1回で書きますので、
    // 中間のバッファは、それより小さいペイロードに対してアロケーションと memcpy を増やすだけに
    // なってしまいます。SequentialScan は、各ファイルが先頭から末尾までちょうど1回読まれることを
    // OS のキャッシュへ伝えるためのものです。
    private static FileStream OpenRead(string path) =>
        new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1,
            FileOptions.Asynchronous | FileOptions.SequentialScan
        );

    private static async ValueTask ReadExactAsync(
        FileStream stream,
        string path,
        byte[] buffer,
        int length,
        CancellationToken cancellationToken
    )
    {
        var offset = 0;
        while (offset < length)
        {
            var read = await stream
                .ReadAsync(buffer, offset, length - offset, cancellationToken)
                .ConfigureAwait(false);
            if (read == 0)
                throw new EndOfStreamException($"Unexpected end of stream while reading '{path}'.");
            offset += read;
        }
    }

    private static async ValueTask<byte[]> ReadAllBytesAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var stream = OpenRead(path);
        var buffer = new byte[stream.Length];
        await ReadExactAsync(stream, path, buffer, buffer.Length, cancellationToken)
            .ConfigureAwait(false);
        return buffer;
    }

    private static async ValueTask<(byte[] Buffer, int Length)> ReadPooledAsync(
        string path,
        CancellationToken cancellationToken
    )
    {
        using var stream = OpenRead(path);
        // 壊れたマニフェストが巨大なファイルだった場合に、そのまま全量を確保しないための上限です。
        if (stream.Length > MaxManifestBytes)
            throw new InvalidDataException(
                $"Manifest file '{path}' is too large ({stream.Length} bytes)."
            );
        var length = checked((int)stream.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(length);
        await ReadExactAsync(stream, path, buffer, length, cancellationToken).ConfigureAwait(false);
        return (buffer, length);
    }

    private static async ValueTask WriteAllBytesAsync(
        string path,
        byte[] data,
        CancellationToken cancellationToken
    )
    {
        using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            bufferSize: 1,
            FileOptions.Asynchronous
        );
        await stream.WriteAsync(data, 0, data.Length, cancellationToken).ConfigureAwait(false);
        // ポインタを切り替える前に、世代の内容がディスクへ出ていることを保証します。
        stream.Flush(flushToDisk: true);
    }
}
