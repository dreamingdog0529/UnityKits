using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace UnityKits.SaveData.Persistence;

/// <summary>
/// Godot の <c>user://</c> 配下へ保存する <see cref="ISaveBackend"/> 実装。
/// </summary>
public sealed class GodotSaveBackend : IVersionedGenerationBackend
{
    private readonly IVersionedGenerationBackend _inner;
    private readonly ILogger<DirectorySaveBackend>? _logger;

    /// <summary>
    /// 指定した <c>user://</c> パスまたは相対パス配下へ保存するバックエンドを生成する。
    /// </summary>
    /// <param name="path"><c>user://</c> で始まるパス、または <c>user://</c> からの相対パス。</param>
    /// <param name="slot">任意のスロット番号。指定時は <see cref="SlotSaveBackend"/> に委譲する。</param>
    /// <param name="logger">任意のロガー。</param>
    public GodotSaveBackend(
        string path = GodotSavePaths.DefaultUserPath,
        int? slot = null,
        ILogger<DirectorySaveBackend>? logger = null
    )
    {
        var (userPath, rootDirectory) = GodotSavePaths.ResolvePair(path);
        UserPath = userPath;
        RootDirectory = rootDirectory;
        Slot = slot;
        _logger = logger;
        _inner = slot is int s
            ? new SlotSaveBackend(RootDirectory, s, logger)
            : new DirectorySaveBackend(RootDirectory, logger);
    }

    private GodotSaveBackend(string userPath, string rootDirectory, int slot, ILogger<DirectorySaveBackend>? logger)
    {
        UserPath = userPath;
        RootDirectory = rootDirectory;
        Slot = slot;
        _logger = logger;
        _inner = new SlotSaveBackend(RootDirectory, slot, logger);
    }

    /// <summary>正規化済みの <c>user://</c> パス。</summary>
    public string UserPath { get; }

    /// <summary>
    /// 解決済みの OS ファイルシステム絶対パス（<see cref="Slot"/> 指定時も <c>slot_N</c> を含まない <see cref="UserPath"/> 側の親ルートディレクトリ）。
    /// </summary>
    public string RootDirectory { get; }

    /// <summary>スロット番号（未指定時は <see langword="null"/>）。</summary>
    public int? Slot { get; }

    /// <summary>スロット未指定の <see cref="GodotSaveBackend"/> を生成する。</summary>
    public static GodotSaveBackend Create(
        string path = GodotSavePaths.DefaultUserPath,
        ILogger<DirectorySaveBackend>? logger = null
    ) => new(path, slot: null, logger: logger);

    /// <summary>同じ <c>user://</c> ルート配下の指定スロット向けバックエンドを返す。</summary>
    public GodotSaveBackend WithSlot(int slot) => new(UserPath, RootDirectory, slot, _logger);

    /// <inheritdoc />
    public ValueTask<SaveBundle?> ReadAsync(CancellationToken cancellationToken = default) =>
        _inner.ReadAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask<SaveReadResult> ReadDetailedAsync(CancellationToken cancellationToken = default) =>
        _inner.ReadDetailedAsync(cancellationToken);

    /// <inheritdoc />
    public ValueTask WriteAsync(SaveBundle bundle, CancellationToken cancellationToken = default) =>
        _inner.WriteAsync(bundle, cancellationToken);

    /// <inheritdoc />
    public ValueTask<SaveWriteResult> WriteConditionalAsync(
        SaveBundle bundle,
        long? expectedGeneration,
        CancellationToken cancellationToken = default
    ) => _inner.WriteConditionalAsync(bundle, expectedGeneration, cancellationToken);

    /// <inheritdoc />
    public ValueTask<SaveBundle?> ReadVerifiedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(verify);
        return _inner.ReadVerifiedAsync(verify, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<SaveReadResult> ReadVerifiedDetailedAsync(
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(verify);
        return _inner.ReadVerifiedDetailedAsync(verify, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask WritePreparedAsync(
        bool seal,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(prepare);
        ArgumentNullException.ThrowIfNull(verify);
        return _inner.WritePreparedAsync(seal, prepare, verify, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<SaveWriteResult> WritePreparedConditionalAsync(
        bool seal,
        long? expectedGeneration,
        Func<SaveStamp, SaveBundle> prepare,
        Func<SaveStamp, SaveBundle, SaveBundle> verify,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(prepare);
        ArgumentNullException.ThrowIfNull(verify);
        return _inner.WritePreparedConditionalAsync(seal, expectedGeneration, prepare, verify, cancellationToken);
    }
}
