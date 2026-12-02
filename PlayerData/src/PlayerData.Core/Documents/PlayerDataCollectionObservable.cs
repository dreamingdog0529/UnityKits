using System;
using R3;

namespace UnityKits.PlayerData.Documents;

internal sealed class PlayerDataCollectionObservable<TKey, T>(IBag<TKey, T> collection) : Observable<BagChange<TKey, T>>
    where TKey : notnull
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<BagChange<TKey, T>> observer) => collection.Changed.Subscribe(observer.OnNext);
}
