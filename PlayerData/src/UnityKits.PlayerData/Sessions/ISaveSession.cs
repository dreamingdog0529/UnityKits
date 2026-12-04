using System;
using System.Threading;
using System.Threading.Tasks;
using R3;
using UnityKits.PlayerData.Validation;

namespace UnityKits.PlayerData.Sessions;

public readonly record struct LoadResult(bool Found, int FormatVersion)
{
    public static LoadResult NotFound { get; } = new(false, 0);
}

/// <summary>
/// セーブセッション。ドキュメントへの書き込みはメモリ上だけで、保存先へ書かれるのは <see cref="CommitAsync"/> の時点だけである。
/// </summary>
public interface ISaveSession : IAsyncDisposable
{
    bool IsDirty { get; }

    bool IsLoaded { get; }

    /// <summary>
    /// 保存先から読み込み、メモリ上のドキュメントを保存済みの内容で置き換える。コミットしていない変更は失われる。
    /// </summary>
    ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// 永続化の境界。メモリ上の全ドキュメントをまとめて保存先へ書く。検証に失敗した場合は何も書かれない。
    /// </summary>
    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    SuppressionScope SuppressNotifications();

    void AddValidator(ISaveValidator validator);

    void AddValidator(Action<ISaveSession> validate);

    Observable<Unit> Loaded { get; }

    Observable<Unit> Committed { get; }

    Observable<bool> DirtyChanged { get; }
}
