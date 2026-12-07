using System;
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
                var unsubscribe = _unsubscribe;
                var handler = _handler;
                if (unsubscribe is null || handler is null)
                    return;

                _unsubscribe = null;
                _handler = null;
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
            Action handler = () => observer.OnNext(Unit.Default);
            _subscribe(handler);
            return new Subscription(_unsubscribe, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private Action<Action>? _unsubscribe;
            private Action? _handler;

            public Subscription(Action<Action> unsubscribe, Action handler)
            {
                _unsubscribe = unsubscribe;
                _handler = handler;
            }

            public void Dispose()
            {
                var unsubscribe = _unsubscribe;
                var handler = _handler;
                if (unsubscribe is null || handler is null)
                    return;

                _unsubscribe = null;
                _handler = null;
                unsubscribe(handler);
            }
        }
    }
}
