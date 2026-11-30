using System;

namespace PlayerData.Documents;

/// <remarks>
/// ペイロード（<typeparamref name="T"/>）は不変として扱ってください。<see cref="Value"/> が返した
/// インスタンスのプロパティをその場で書き換えても、変更としては追跡されません（版も dirty 状態も
/// 変わりません）ので、その書き換えはコミットに反映されず、黙って失われます。書き換えは
/// <see cref="Update(System.Func{T, T})"/> や <see cref="Replace(T)"/> を通して、新しいインスタンスを
/// 渡す形で行ってください。レコード型のように、書き換えで新しいインスタンスを作る型が向いています。
/// </remarks>
public interface IDoc<T>
    where T : class
{
    T Value { get; }

    // updater は CAS の競合時に複数回実行されることがありますので、純粋に（副作用なしで）書いてください。
    T Update(Func<T, T> updater);

    T Update<TState>(TState state, Func<TState, T, T> updater);

    T Replace(T value);

    event Action<DocChange<T>>? Changed;
}
