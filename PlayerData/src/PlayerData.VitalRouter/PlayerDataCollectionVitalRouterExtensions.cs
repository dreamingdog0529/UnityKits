using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using global::VitalRouter;
using PlayerData.Documents;

namespace PlayerData.VitalRouter;

public static class PlayerDataCollectionVitalRouterExtensions
{
    public static IDisposable PublishChangesTo<TKey, T>(this IBag<TKey, T> collection, ICommandPublisher publisher)
        where TKey : notnull
        where T : class => new Subscription<TKey, T>(collection, publisher);

    private sealed class Subscription<TKey, T> : IDisposable
        where TKey : notnull
        where T : class
    {
        private IBag<TKey, T>? _collection;
        private readonly ICommandPublisher _publisher;

        public Subscription(IBag<TKey, T> collection, ICommandPublisher publisher)
        {
            _collection = collection;
            _publisher = publisher;
            collection.Changed += OnChanged;
        }

        [SuppressMessage("Usage", "CA2012", Justification = "Changed イベントのハンドラは同期シグネチャであり、発行はファイア・アンド・フォーゲットが設計。購読解除は Dispose で行う。")]
        private void OnChanged(BagChange<TKey, T> change) => _publisher.PublishAsync(new PlayerDataCollectionChangedCommand<TKey, T>(change));

        public void Dispose()
        {
            var collection = Interlocked.Exchange(ref _collection, null);
            if (collection is not null)
                collection.Changed -= OnChanged;
        }
    }
}
