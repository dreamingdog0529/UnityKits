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
            var subscription = new Subscription(_unsubscribe, observer);
            _subscribe(subscription.Handler);
            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private Action<Action<T>>? _unsubscribe;
            private readonly Observer<T> _observer;
            private int _disposed;

            public Subscription(Action<Action<T>> unsubscribe, Observer<T> observer)
            {
                _unsubscribe = unsubscribe;
                _observer = observer;
                Handler = OnEvent;
            }

            public Action<T> Handler { get; }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                unsubscribe?.Invoke(Handler);
            }

            private void OnEvent(T value)
            {
                if (Volatile.Read(ref _disposed) != 0)
                    return;

                _observer.OnNext(value);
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
            private int _disposed;

            public Subscription(Action<Action> unsubscribe, Observer<Unit> observer)
            {
                _unsubscribe = unsubscribe;
                _observer = observer;
                Handler = OnEvent;
            }

            public Action Handler { get; }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0)
                    return;

                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                unsubscribe?.Invoke(Handler);
            }

            private void OnEvent()
            {
                if (Volatile.Read(ref _disposed) != 0)
                    return;

                _observer.OnNext(Unit.Default);
            }
        }
    }
}
