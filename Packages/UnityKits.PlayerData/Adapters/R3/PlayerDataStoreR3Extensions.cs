using System;
using R3;

namespace UnityKits.PlayerData.Documents;

public static class PlayerDataStoreR3Extensions
{
    public static Observable<T> AsObservable<T>(this IDoc<T> store, bool replayCurrent = true)
        where T : class
    {
        if (store is null)
        {
            throw new ArgumentNullException(nameof(store));
        }

        return new PlayerDataStoreObservable<T>(store, replayCurrent);
    }

    public static Observable<DocChange<T>> AsChangeObservable<T>(this IDoc<T> store, bool replayCurrent = false)
        where T : class
    {
        if (store is null)
        {
            throw new ArgumentNullException(nameof(store));
        }

        return new PlayerDataStoreChangeObservable<T>(store, replayCurrent);
    }
}
