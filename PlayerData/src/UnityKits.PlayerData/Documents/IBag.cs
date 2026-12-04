using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.PlayerData.Documents;

/// <summary>
/// キー付きコレクションのドキュメント。書き換えはメモリ上だけで、保存先へ書かれるのはセッションの CommitAsync の時点だけである。
/// </summary>
public interface IBag<TKey, T> : IEnumerable<T>
    where TKey : notnull
    where T : class
{
    int Count { get; }

    IReadOnlyDictionary<TKey, T> Snapshot { get; }

    bool ContainsKey(TKey key);

    bool TryGetValue(TKey key, out T value);

    T this[TKey key] { get; }

    T Upsert(T entity);

    T Set(TKey key, T entity);

    bool TryUpdate(TKey key, Func<T, T> updater, out T updated);

    T Update(TKey key, Func<T, T> updater);

    T GetOrAdd(TKey key, Func<TKey, T> factory);

    bool TryUpdate<TState>(TKey key, TState state, Func<TState, T, T> updater, out T updated);

    T Update<TState>(TKey key, TState state, Func<TState, T, T> updater);

    T GetOrAdd<TState>(TKey key, TState state, Func<TKey, TState, T> factory);

    bool Remove(TKey key);

    void Clear();

    Observable<BagChange<TKey, T>> Changed { get; }
}
