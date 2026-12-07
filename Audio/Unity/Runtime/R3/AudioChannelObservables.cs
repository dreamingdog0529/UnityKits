using System;
using System.Threading;
using R3;

namespace UnityKits.Audio
{
    // チャネル側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class ChannelStateObservable<T> : Observable<T>
    {
        private readonly AudioChannel _channel;
        private readonly Func<AudioChannel, T> _getter;
        private readonly Action<AudioChannel, Action<T>> _subscribe;
        private readonly Action<AudioChannel, Action<T>> _unsubscribe;
        private readonly bool _replayCurrent;

        public ChannelStateObservable(
            AudioChannel channel,
            Func<AudioChannel, T> getter,
            Action<AudioChannel, Action<T>> subscribe,
            Action<AudioChannel, Action<T>> unsubscribe,
            bool replayCurrent
        )
        {
            _channel = channel;
            _getter = getter;
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_getter(_channel));
            }

            return new Subscription(_channel, _subscribe, _unsubscribe, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private AudioChannel? _channel;
            private Action<AudioChannel, Action<T>>? _unsubscribe;
            private Action<T>? _handler;

            public Subscription(
                AudioChannel channel,
                Action<AudioChannel, Action<T>> subscribe,
                Action<AudioChannel, Action<T>> unsubscribe,
                Observer<T> observer
            )
            {
                _channel = channel;
                _unsubscribe = unsubscribe;
                _handler = observer.OnNext;
                subscribe(channel, _handler);
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var channel = Interlocked.Exchange(ref _channel, null);
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                if (channel is not null && unsubscribe is not null)
                {
                    unsubscribe(channel, handler);
                }
            }
        }
    }

    internal sealed class ChannelPlayedObservable : Observable<AudioPlaybackEvent>
    {
        private readonly AudioChannel _channel;

        public ChannelPlayedObservable(AudioChannel channel)
        {
            _channel = channel;
        }

        protected override IDisposable SubscribeCore(Observer<AudioPlaybackEvent> observer) =>
            new Subscription(_channel, observer);

        private sealed class Subscription : IDisposable
        {
            private AudioChannel? _channel;
            private Action<AudioPlaybackEvent>? _handler;

            public Subscription(AudioChannel channel, Observer<AudioPlaybackEvent> observer)
            {
                _channel = channel;
                _handler = observer.OnNext;
                channel.Played += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var channel = Interlocked.Exchange(ref _channel, null);
                if (channel is not null)
                {
                    channel.Played -= handler;
                }
            }
        }
    }

    internal sealed class ChannelStoppedObservable : Observable<Unit>
    {
        private readonly AudioChannel _channel;

        public ChannelStoppedObservable(AudioChannel channel)
        {
            _channel = channel;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer) => new Subscription(_channel, observer);

        private sealed class Subscription : IDisposable
        {
            private AudioChannel? _channel;
            private Action? _handler;

            public Subscription(AudioChannel channel, Observer<Unit> observer)
            {
                _channel = channel;
                _handler = () => observer.OnNext(Unit.Default);
                channel.Stopped += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var channel = Interlocked.Exchange(ref _channel, null);
                if (channel is not null)
                {
                    channel.Stopped -= handler;
                }
            }
        }
    }
}
