using System;
using System.Threading;
using global::MessagePipe;
using PlayerData.Documents;

namespace PlayerData.MessagePipe;

public static class PlayerDataCollectionMessagePipeExtensions
{
    public static IDisposable PublishChangesTo<TKey, T>(this IBag<TKey, T> collection, IPublisher<BagChange<TKey, T>> publisher)
        where TKey : notnull
        where T : class => new Subscription<TKey, T>(collection, publisher);

    private sealed class Subscription<TKey, T> : IDisposable
        where TKey : notnull
        where T : class
    {
        private IBag<TKey, T>? _collection;
        private readonly IPublisher<BagChange<TKey, T>> _publisher;

        public Subscription(IBag<TKey, T> collection, IPublisher<BagChange<TKey, T>> publisher)
        {
            _collection = collection;
            _publisher = publisher;
            collection.Changed += OnChanged;
        }

        private void OnChanged(BagChange<TKey, T> change) => _publisher.Publish(change);

        public void Dispose()
        {
            var collection = Interlocked.Exchange(ref _collection, null);
            if (collection is not null)
                collection.Changed -= OnChanged;
        }
    }
}
