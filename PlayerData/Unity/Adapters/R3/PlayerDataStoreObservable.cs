using System;
using System.Threading;
using R3;

namespace UnityKits.PlayerData.Documents;

// 素の Subject<T> を Changed につなぐ形にはしない。Changed がストアの生存期間ずっと参照を持ち続け、ずっと外れなくなってしまうため
internal sealed class PlayerDataStoreObservable<T> : Observable<T>
    where T : class
{
    private readonly IDoc<T> _store;
    private readonly bool _replayCurrent;

    public PlayerDataStoreObservable(IDoc<T> store, bool replayCurrent)
    {
        _store = store;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<T> observer)
    {
        if (_replayCurrent)
        {
            observer.OnNext(_store.Value);
        }

        return new Subscription(_store, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private readonly Observer<T> _observer;
        private IDoc<T>? _store;
        private Action<DocChange<T>>? _handler;

        public Subscription(IDoc<T> store, Observer<T> observer)
        {
            _store = store;
            _observer = observer;
            _handler = OnChanged;
            store.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var store = Interlocked.Exchange(ref _store, null);
            if (store is not null)
            {
                store.Changed -= handler;
            }
        }

        private void OnChanged(DocChange<T> change) => _observer.OnNext(change.Current);
    }
}

internal sealed class PlayerDataStoreChangeObservable<T> : Observable<DocChange<T>>
    where T : class
{
    private readonly IDoc<T> _store;
    private readonly bool _replayCurrent;

    public PlayerDataStoreChangeObservable(IDoc<T> store, bool replayCurrent)
    {
        _store = store;
        _replayCurrent = replayCurrent;
    }

    protected override IDisposable SubscribeCore(Observer<DocChange<T>> observer)
    {
        if (_replayCurrent)
        {
            observer.OnNext(new DocChange<T>(null, _store.Value));
        }

        return new Subscription(_store, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private IDoc<T>? _store;
        private Action<DocChange<T>>? _handler;

        public Subscription(IDoc<T> store, Observer<DocChange<T>> observer)
        {
            _store = store;
            _handler = observer.OnNext;
            store.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var store = Interlocked.Exchange(ref _store, null);
            if (store is not null)
            {
                store.Changed -= handler;
            }
        }
    }
}
