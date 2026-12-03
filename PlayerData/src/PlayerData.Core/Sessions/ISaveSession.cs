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

public interface ISaveSession : IAsyncDisposable
{
    bool IsDirty { get; }

    bool IsLoaded { get; }

    ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default);

    ValueTask CommitAsync(CancellationToken cancellationToken = default);

    SuppressionScope SuppressNotifications();

    void AddValidator(ISaveValidator validator);

    void AddValidator(Action<ISaveSession> validate);

    Observable<Unit> Loaded { get; }

    Observable<Unit> Committed { get; }

    Observable<bool> DirtyChanged { get; }
}
