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

    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    void ResetToDefaults();

    SuppressionScope SuppressNotifications();

    ISaveSession AddValidator(ISaveValidator validator);

    ISaveSession AddValidator(Action<ISaveSession> validate);

    event Action? Loaded;

    event Action? Committed;

    event Action<bool>? DirtyChanged;
}
