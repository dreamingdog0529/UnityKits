using System;
using System.Threading;
using R3;

namespace UnityKits.Debug
{
    internal sealed class EventObservable<T> : Observable<T>
    {
        private readonly Action<Action<T>> _subscribe;
        private readonly Action<Action<T>> _unsubscribe;

        public EventObservable(Action<Action<T>> subscribe, Action<Action<T>> unsubscribe)
        {
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            Action<T> handler = observer.OnNext;
            _subscribe(handler);
            return new Subscription(_unsubscribe, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private Action<Action<T>>? _unsubscribe;
            private Action<T>? _handler;

            public Subscription(Action<Action<T>> unsubscribe, Action<T> handler)
            {
                _unsubscribe = unsubscribe;
                _handler = handler;
            }

            public void Dispose()
            {
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                var handler = Interlocked.Exchange(ref _handler, null);
                if (unsubscribe is null || handler is null)
                    return;

                unsubscribe(handler);
            }
        }
    }

    internal sealed class UnitEventObservable : Observable<Unit>
    {
        private readonly Action<Action> _subscribe;
        private readonly Action<Action> _unsubscribe;

        public UnitEventObservable(Action<Action> subscribe, Action<Action> unsubscribe)
        {
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer)
        {
            var subscription = new Subscription(_unsubscribe, observer);
            _subscribe(subscription.Handler);
            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private Action<Action>? _unsubscribe;
            private readonly Observer<Unit> _observer;

            public Subscription(Action<Action> unsubscribe, Observer<Unit> observer)
            {
                _unsubscribe = unsubscribe;
                _observer = observer;
                Handler = OnEvent;
            }

            public Action Handler { get; }

            public void Dispose()
            {
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                if (unsubscribe is null)
                    return;

                unsubscribe(Handler);
            }

            private void OnEvent() => _observer.OnNext(Unit.Default);
        }
    }
}
