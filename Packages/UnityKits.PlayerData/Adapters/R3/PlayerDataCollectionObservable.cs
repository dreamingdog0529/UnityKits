using System;
using System.Threading;
using R3;

namespace UnityKits.PlayerData.Documents;

internal sealed class PlayerDataCollectionObservable<TKey, T> : Observable<BagChange<TKey, T>>
    where TKey : notnull
    where T : class
{
    private readonly IBag<TKey, T> _collection;

    public PlayerDataCollectionObservable(IBag<TKey, T> collection)
    {
        _collection = collection;
    }

    protected override IDisposable SubscribeCore(Observer<BagChange<TKey, T>> observer) => new Subscription(_collection, observer);

    private sealed class Subscription : IDisposable
    {
        private IBag<TKey, T>? _collection;
        private Action<BagChange<TKey, T>>? _handler;

        public Subscription(IBag<TKey, T> collection, Observer<BagChange<TKey, T>> observer)
        {
            _collection = collection;
            _handler = observer.OnNext;
            collection.Changed += _handler;
        }

        public void Dispose()
        {
            var handler = Interlocked.Exchange(ref _handler, null);
            if (handler is null)
            {
                return;
            }

            var collection = Interlocked.Exchange(ref _collection, null);
            if (collection is not null)
            {
                collection.Changed -= handler;
            }
        }
    }
}
