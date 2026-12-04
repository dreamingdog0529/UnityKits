namespace UnityKits.PlayerData.Documents;

public enum PlayerDataChangeKind
{
    Upserted,
    Removed,
    Cleared,
}

public readonly record struct DocChange<T>(T? Previous, T Current)
    where T : class;

public readonly record struct BagChange<TKey, T>(TKey Key, PlayerDataChangeKind Kind, T? Previous, T? Value)
    where TKey : notnull
    where T : class;
