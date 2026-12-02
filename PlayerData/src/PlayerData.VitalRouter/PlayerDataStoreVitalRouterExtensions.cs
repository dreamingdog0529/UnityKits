using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using global::VitalRouter;
using PlayerData.Documents;

namespace PlayerData.VitalRouter;

public static class PlayerDataStoreVitalRouterExtensions
{
    public static IDisposable PublishChangesTo<T>(this IDoc<T> store, ICommandPublisher publisher)
        where T : class => new Subscription<T>(store, publisher);

    private sealed class Subscription<T> : IDisposable
        where T : class
    {
        private IDoc<T>? _store;
        private readonly ICommandPublisher _publisher;

        public Subscription(IDoc<T> store, ICommandPublisher publisher)
        {
            _store = store;
            _publisher = publisher;
            store.Changed += OnChanged;
        }

        [SuppressMessage("Usage", "CA2012", Justification = "Changed イベントのハンドラは同期シグネチャであり、発行はファイア・アンド・フォーゲットが設計。購読解除は Dispose で行う。")]
        private void OnChanged(DocChange<T> change) => _publisher.PublishAsync(new PlayerDataChangedCommand<T>(change.Current, change.Previous));

        public void Dispose()
        {
            var store = Interlocked.Exchange(ref _store, null);
            if (store is not null)
                store.Changed -= OnChanged;
        }
    }
}
