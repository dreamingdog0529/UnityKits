using System;
using System.Collections.Generic;

namespace UnityKits.SaveData.Documents;

/// <summary>
/// キー付きコレクションのドキュメント。書き換えはメモリ上だけで、保存先へ書かれるのはセッションの CommitAsync の時点だけである。
/// 格納された要素インスタンスは不変として扱う必要があり、取得した参照を直接書き換えることは禁止される。
/// 直接書き換えても dirty にならず、Changed 通知も発火せず、CommitAsync 時に古いキャッシュ済みバイト列が使われ得るため、
/// 変更は必ず Upsert、Set、Update、TryUpdate で新しいインスタンスを渡して行う。
/// </summary>
public interface IBag<TKey, T> : IEnumerable<T>
    where TKey : notnull
    where T : class
{
    int Count { get; }

    /// <summary>
    /// 呼び出し時点の内容を固定した読み取り専用スナップショットを返す。後続の更新で内容は変化しない。
    /// 要素インスタンス自体の直接書き換えは禁止される。
    /// </summary>
    IReadOnlyDictionary<TKey, T> Snapshot { get; }

    bool ContainsKey(TKey key);

    /// <summary>
    /// キーに対応する要素を取得する。返却されたインスタンスを直接書き換えてはならない。
    /// </summary>
    bool TryGetValue(TKey key, out T value);

    /// <summary>
    /// キーに対応する要素を取得する。返却されたインスタンスを直接書き換えてはならない。
    /// </summary>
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

    event Action<BagChange<TKey, T>>? Changed;
}
