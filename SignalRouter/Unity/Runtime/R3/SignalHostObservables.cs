using System;
using System.Threading;
using R3;

namespace UnityKits.SignalRouter
{
    // ホスト側に Subject や ReactiveProperty を常駐させない。購読中のみ C# イベントへ接続する。
    // NOTE: SignalHost.Disposed イベントが追加・公開された後は、購読時に併せて登録し、
    // ホスト破棄時に observer.OnCompleted() を通知して Subscription を自動解除する。
    internal sealed class HostEventObservable<T> : Observable<T>
    {
        private readonly SignalHost _host;
        private readonly Action<SignalHost, Action<T>> _subscribe;
        private readonly Action<SignalHost, Action<T>> _unsubscribe;
        private readonly Func<SignalHost, T>? _getCurrent;
        private readonly bool _replayCurrent;

        public HostEventObservable(
            SignalHost host,
            Action<SignalHost, Action<T>> subscribe,
            Action<SignalHost, Action<T>> unsubscribe,
            Func<SignalHost, T>? getCurrent = null,
            bool replayCurrent = false
        )
        {
            _host = host;
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
            _getCurrent = getCurrent;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            // replayCurrent: true 時の同期再入によるイベント取りこぼしを防ぐため、先にイベント購読を登録する。
            var subscription = new Subscription(_host, observer, _subscribe, _unsubscribe);

            if (_replayCurrent && _getCurrent is not null)
            {
                try
                {
                    observer.OnNext(_getCurrent(_host));
                }
                catch
                {
                    subscription.Dispose();
                    throw;
                }

                // Take(1) 等で OnNext 内に同期解除された場合は即座に購読を破棄する。
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return subscription;
                }
            }

            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private SignalHost? _host;
            private Action<SignalHost, Action<T>>? _unsubscribe;
            private Action<T>? _handler;
            private Observer<T>? _observer;

            public Subscription(
                SignalHost host,
                Observer<T> observer,
                Action<SignalHost, Action<T>> subscribe,
                Action<SignalHost, Action<T>> unsubscribe
            )
            {
                _host = host;
                _observer = observer;
                _unsubscribe = unsubscribe;
                _handler = observer.OnNext;
                subscribe(host, _handler);
                host.Disposed += OnHostDisposed;
            }

            private void OnHostDisposed()
            {
                var observer = Interlocked.Exchange(ref _observer, null);
                Dispose();
                if (observer is not null && !observer.IsDisposed)
                {
                    observer.OnCompleted();
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                Interlocked.Exchange(ref _observer, null);
                var host = Interlocked.Exchange(ref _host, null);
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                if (host is not null)
                {
                    host.Disposed -= OnHostDisposed;
                    unsubscribe?.Invoke(host, handler);
                }
            }
        }
    }
}
