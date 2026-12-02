using System;
using System.Threading;
using PlayerData.Documents;
using R3;

namespace PlayerData.R3;

internal sealed class PlayerDataCollectionObservable<TKey, T>(IBag<TKey, T> collection) : Observable<BagChange<TKey, T>>
    where TKey : notnull
    where T : class
{
    protected override IDisposable SubscribeCore(Observer<BagChange<TKey, T>> observer)
    {
        return new Subscription(collection, observer);
    }

    private sealed class Subscription : IDisposable
    {
        private IBag<TKey, T>? _collection;
        private readonly Observer<BagChange<TKey, T>> _observer;

        public Subscription(IBag<TKey, T> collection, Observer<BagChange<TKey, T>> observer)
        {
            _collection = collection;
            _observer = observer;
            collection.Changed += OnChanged;
        }

        private void OnChanged(BagChange<TKey, T> change) => _observer.OnNext(change);

        public void Dispose()
        {
            var collection = Interlocked.Exchange(ref _collection, null);
            if (collection is not null)
                collection.Changed -= OnChanged;
        }
    }
}
