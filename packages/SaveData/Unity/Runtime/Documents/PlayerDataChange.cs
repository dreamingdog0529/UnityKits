namespace UnityKits.SaveData.Documents;

public enum PlayerDataChangeKind
{
    Upserted,
    Removed,
    Cleared,
}

/// <summary>
/// 単一ドキュメントの変更通知。Previous および Current の参照先インスタンスを直接書き換えてはならない。
/// </summary>
public readonly record struct DocChange<T>(T? Previous, T Current)
    where T : class;

/// <summary>
/// コレクションドキュメントの変更通知。Previous および Value の参照先インスタンスを直接書き換えてはならない。
/// </summary>
public readonly record struct BagChange<TKey, T>(TKey Key, PlayerDataChangeKind Kind, T? Previous, T? Value)
    where TKey : notnull
    where T : class;
