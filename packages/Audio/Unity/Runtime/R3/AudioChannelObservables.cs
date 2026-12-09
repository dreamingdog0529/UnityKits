using System;
using System.Collections.Generic;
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
            var subscription = new Subscription(_channel, _subscribe, _unsubscribe, observer, _replayCurrent);
            if (_replayCurrent)
            {
                subscription.ReplayAndDrain(_getter(_channel));
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }
            }

            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private AudioChannel? _channel;
            private Action<AudioChannel, Action<T>>? _unsubscribe;
            private Observer<T>? _observer;
            private Action<T>? _handler;
            private Queue<T>? _replayBuffer;
            private bool _replaying;

            public Subscription(
                AudioChannel channel,
                Action<AudioChannel, Action<T>> subscribe,
                Action<AudioChannel, Action<T>> unsubscribe,
                Observer<T> observer,
                bool startReplaying
            )
            {
                _channel = channel;
                _unsubscribe = unsubscribe;
                _observer = observer;
                _replaying = startReplaying;
                _handler = OnValueChanged;
                subscribe(channel, _handler);
            }

            public void ReplayAndDrain(T initialValue)
            {
                try
                {
                    var observer = _observer;
                    if (observer is null || observer.IsDisposed)
                    {
                        return;
                    }

                    observer.OnNext(initialValue);

                    while (_replayBuffer is not null && _replayBuffer.Count > 0)
                    {
                        observer = _observer;
                        if (observer is null || observer.IsDisposed)
                        {
                            break;
                        }

                        observer.OnNext(_replayBuffer.Dequeue());
                    }
                }
                finally
                {
                    _replaying = false;
                    _replayBuffer = null;
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                _observer = null;
                _replayBuffer = null;
                _replaying = false;

                var channel = Interlocked.Exchange(ref _channel, null);
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                if (channel is not null && unsubscribe is not null)
                {
                    unsubscribe(channel, handler);
                }
            }

            private void OnValueChanged(T value)
            {
                var observer = _observer;
                if (observer is null || observer.IsDisposed)
                {
                    return;
                }

                if (_replaying)
                {
                    _replayBuffer ??= new Queue<T>();
                    _replayBuffer.Enqueue(value);
                    return;
                }

                observer.OnNext(value);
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
            private Observer<Unit>? _observer;
            private Action? _handler;

            public Subscription(AudioChannel channel, Observer<Unit> observer)
            {
                _channel = channel;
                _observer = observer;
                _handler = OnStopped;
                channel.Stopped += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                _observer = null;
                var channel = Interlocked.Exchange(ref _channel, null);
                if (channel is not null)
                {
                    channel.Stopped -= handler;
                }
            }

            private void OnStopped() => _observer?.OnNext(Unit.Default);
        }
    }
}
