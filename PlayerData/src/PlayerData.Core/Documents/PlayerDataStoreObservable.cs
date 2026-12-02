using System;
using R3;

namespace UnityKits.PlayerData.Documents;

// 素の Subject<T> を Changed につなぐ形にはしない。Changed がストアの生存期間ずっと参照を持ち続け、ずっと外れなくなってしまうため
internal sealed class PlayerDataStoreObservable<T>(IDoc<T> store, bool replayCurrent) : Observable<T>
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<T> observer)
    {
        if (replayCurrent)
            observer.OnNext(store.Value);

        return store.Changed.Subscribe(change => observer.OnNext(change.Current));
    }
}

internal sealed class PlayerDataStoreChangeObservable<T>(IDoc<T> store, bool replayCurrent) : Observable<DocChange<T>>
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<DocChange<T>> observer)
    {
        if (replayCurrent)
            observer.OnNext(new DocChange<T>(null, store.Value, DataChangeCause.UserWrite));

        return store.Changed.Subscribe(observer.OnNext);
    }
}
