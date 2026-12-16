using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Sessions;

public readonly record struct LoadResult(bool Found, int FormatVersion)
{
    public static LoadResult NotFound { get; } = new(false, 0);
}

/// <summary>
/// セーブ操作の反映完了後に通知購読者が例外を送出したことを表す例外。
/// </summary>
public sealed class SaveNotificationException : Exception
{
    public SaveNotificationException(
        string operation,
        bool isDirty,
        Exception innerException,
        LoadResult? loadResult = null
    )
        : base(
            $"Save session '{operation}' completed, but one or more notification subscribers threw an exception.",
            innerException ?? throw new ArgumentNullException(nameof(innerException))
        )
    {
        if (string.IsNullOrEmpty(operation))
            throw new ArgumentException("Operation must be non-empty.", nameof(operation));
        Operation = operation;
        IsDirty = isDirty;
        LoadResult = loadResult;
    }

    public string Operation { get; }

    public bool IsDirty { get; }

    public LoadResult? LoadResult { get; }
}

/// <summary>
/// セーブセッション。ドキュメントへの書き込みはメモリ上だけで、保存先へ書かれるのは <see cref="CommitAsync"/> の時点だけである。
/// </summary>
public interface ISaveSession : IAsyncDisposable
{
    bool IsDirty { get; }

    bool IsLoaded { get; }

    int LastLoadedFormatVersion { get; }

    IReadOnlyList<string> DocumentKeys { get; }

    IReadOnlyList<string> GetDirtyDocumentKeys();

    ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 受付時点で既に存在していた未保存の変更を明示的に破棄して保存先から再読み込みする。
    /// 受付後に発生した新規変更は破棄せず、競合として中断する。
    /// </summary>
    ValueTask ReloadDiscardingChangesAsync(CancellationToken cancellationToken = default);

    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    void ResetToDefaults();

    SuppressionScope SuppressNotifications();

    ISaveSession AddValidator(ISaveValidator validator);

    ISaveSession AddValidator(Action<ISaveSession> validate);

    event Action? Loaded;

    event Action? Committed;

    event Action<bool>? DirtyChanged;
}
