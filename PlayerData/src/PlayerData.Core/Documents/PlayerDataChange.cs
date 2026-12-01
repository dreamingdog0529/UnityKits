using System.Diagnostics.CodeAnalysis;

namespace PlayerData.Documents;

public enum DataChangeCause
{
    UserWrite,
    Loaded,
}

public enum PlayerDataChangeKind
{
    Upserted,
    Removed,
    Cleared,
}

public readonly record struct DocChange<T>(T? Previous, T Current, DataChangeCause Cause)
    where T : class;

public readonly record struct BagChange<TKey, T>(TKey Key, PlayerDataChangeKind Kind, T? Previous, T? Value, DataChangeCause Cause)
    where TKey : notnull
    where T : class;

// アダプターパッケージが PlayerDataChange の形で変更を受け取れるようにするための別名です。
public readonly record struct PlayerDataChange<TKey, T>(TKey Key, PlayerDataChangeKind Kind, T? Value)
    where TKey : notnull
    where T : class
{
    [SuppressMessage("Design", "CA1000:Do not declare static members on generic types", Justification = "From は PlayerDataChange<TKey, T> の中核 API の形であり、意図的に静的メンバーとして公開している")]
    public static PlayerDataChange<TKey, T> From(BagChange<TKey, T> change) => new(change.Key, change.Kind, change.Value);
}
