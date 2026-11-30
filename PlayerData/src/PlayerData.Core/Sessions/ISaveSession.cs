using System;
using System.Threading;
using System.Threading.Tasks;
using PlayerData.Validation;

namespace PlayerData.Sessions;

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

    // 破棄されるまでの間、ストアの Changed と DirtyChanged を抑えておき、破棄のタイミングで
    // まとめた通知を流します。スコープを開くときにアロケーションが起きないよう、戻り値は具象の
    // struct にしています（IDisposable にするとボックス化してしまうためです）。各スコープは
    // ちょうど1回だけ破棄してください。`using` を使えば自然にそうなります。
    SuppressionScope SuppressNotifications();

    void AddValidator(ISaveValidator validator);

    void AddValidator(Action<ISaveSession> validate);

    event Action? Loaded;
    event Action? Committed;

    event Action<bool>? DirtyChanged;
}
