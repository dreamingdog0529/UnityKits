using System;
using R3;

namespace UnityKits.PlayerData.Documents;

/// <summary>
/// 単一値のドキュメント。書き換えはメモリ上だけで、保存先へ書かれるのはセッションの CommitAsync の時点だけである。
/// </summary>
public interface IDoc<T>
    where T : class
{
    T Value { get; }

    T Update(Func<T, T> updater);

    T Update<TState>(TState state, Func<TState, T, T> updater);

    T Replace(T value);

    Observable<DocChange<T>> Changed { get; }
}
