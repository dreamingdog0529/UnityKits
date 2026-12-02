using System;
using System.Threading;
using PlayerData.Documents;
using R3;

namespace PlayerData.R3;

// 素の Subject<T> を Changed につなぐ形にはしない。Changed がストアの生存期間ずっと参照を持ち続け、ずっと外れなくなってしまうため
internal sealed class PlayerDataStoreObservable<T>(IDoc<T> store, bool replayCurrent) : Observable<T>
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<T> observer)
    {
        if (replayCurrent)
            observer.OnNext(store.Value);

        return new Subscription(store, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private IDoc<T>? _store;
        private readonly Observer<T> _observer;

        public Subscription(IDoc<T> store, Observer<T> observer)
        {
            _store = store;
            _observer = observer;
            store.Changed += OnChanged;
        }

        private void OnChanged(DocChange<T> change) => _observer.OnNext(change.Current);

        public void Dispose()
        {
            var store = Interlocked.Exchange(ref _store, null);
            if (store is not null)
                store.Changed -= OnChanged;
        }
    }
}

internal sealed class PlayerDataStoreChangeObservable<T>(IDoc<T> store, bool replayCurrent) : Observable<DocChange<T>>
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<DocChange<T>> observer)
    {
        if (replayCurrent)
            observer.OnNext(new DocChange<T>(null, store.Value, DataChangeCause.UserWrite));

        return new Subscription(store, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private IDoc<T>? _store;
        private readonly Observer<DocChange<T>> _observer;

        public Subscription(IDoc<T> store, Observer<DocChange<T>> observer)
        {
            _store = store;
            _observer = observer;
            store.Changed += OnChanged;
        }

        private void OnChanged(DocChange<T> change) => _observer.OnNext(change);

        public void Dispose()
        {
            var store = Interlocked.Exchange(ref _store, null);
            if (store is not null)
                store.Changed -= OnChanged;
        }
    }
}
