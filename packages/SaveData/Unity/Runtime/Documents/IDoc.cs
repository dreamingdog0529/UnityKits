using System;

namespace UnityKits.SaveData.Documents;

/// <summary>
/// 単一値のドキュメント。書き換えはメモリ上だけで、保存先へ書かれるのはセッションの CommitAsync の時点だけである。
/// 格納された値インスタンスは不変として扱う必要があり、取得した参照を直接書き換えることは禁止される。
/// 直接書き換えても dirty にならず、Changed 通知も発火せず、CommitAsync 時に古いキャッシュ済みバイト列が使われ得るため、
/// 変更は必ず Update または Replace で新しいインスタンスを渡して行う。
/// </summary>
public interface IDoc<T>
    where T : class
{
    /// <summary>
    /// 現在の値参照を返す。返却されたインスタンスを直接書き換えてはならない。
    /// </summary>
    T Value { get; }

    T Update(Func<T, T> updater);

    T Update<TState>(TState state, Func<TState, T, T> updater);

    T Replace(T value);

    event Action<DocChange<T>>? Changed;
}
