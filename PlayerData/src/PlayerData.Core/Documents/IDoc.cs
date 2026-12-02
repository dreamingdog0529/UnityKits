using System;

namespace PlayerData.Documents;

public interface IDoc<T>
    where T : class
{
    T Value { get; }

    T Update(Func<T, T> updater);

    T Update<TState>(TState state, Func<TState, T, T> updater);

    T Replace(T value);

    event Action<DocChange<T>>? Changed;
}
