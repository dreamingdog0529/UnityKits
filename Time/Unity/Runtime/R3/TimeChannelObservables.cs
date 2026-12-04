using System;
using System.Threading;
using R3;

namespace UnityKits.Time
{
    // チャネル側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class ScaleObservable : Observable<float>
    {
        private readonly TimeChannel _channel;
        private readonly bool _replayCurrent;

        public ScaleObservable(TimeChannel channel, bool replayCurrent)
        {
            _channel = channel;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<float> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_channel.Scale);
            }

            return new ScaleSubscription(_channel, observer);
        }

        private sealed class ScaleSubscription : IDisposable
        {
            private TimeChannel? _channel;
            private Action<float>? _handler;

            public ScaleSubscription(TimeChannel channel, Observer<float> observer)
            {
                _channel = channel;
                _handler = observer.OnNext;
                channel.ScaleChanged += _handler;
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
                    channel.ScaleChanged -= handler;
                }
            }
        }
    }

    internal sealed class EffectiveScaleObservable : Observable<float>
    {
        private readonly TimeChannel _channel;
        private readonly bool _replayCurrent;

        public EffectiveScaleObservable(TimeChannel channel, bool replayCurrent)
        {
            _channel = channel;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<float> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_channel.EffectiveScale);
            }

            return new EffectiveScaleSubscription(_channel, observer);
        }

        private sealed class EffectiveScaleSubscription : IDisposable
        {
            private TimeChannel? _channel;
            private Action<float>? _handler;

            public EffectiveScaleSubscription(TimeChannel channel, Observer<float> observer)
            {
                _channel = channel;
                _handler = observer.OnNext;
                channel.EffectiveScaleChanged += _handler;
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
                    channel.EffectiveScaleChanged -= handler;
                }
            }
        }
    }

    internal sealed class IsPausedObservable : Observable<bool>
    {
        private readonly TimeChannel _channel;
        private readonly bool _replayCurrent;

        public IsPausedObservable(TimeChannel channel, bool replayCurrent)
        {
            _channel = channel;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_channel.IsPaused);
            }

            return new IsPausedSubscription(_channel, observer);
        }

        private sealed class IsPausedSubscription : IDisposable
        {
            private TimeChannel? _channel;
            private Action<bool>? _handler;

            public IsPausedSubscription(TimeChannel channel, Observer<bool> observer)
            {
                _channel = channel;
                _handler = observer.OnNext;
                channel.IsPausedChanged += _handler;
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
                    channel.IsPausedChanged -= handler;
                }
            }
        }
    }

    internal sealed class IsEffectivelyPausedObservable : Observable<bool>
    {
        private readonly TimeChannel _channel;
        private readonly bool _replayCurrent;

        public IsEffectivelyPausedObservable(TimeChannel channel, bool replayCurrent)
        {
            _channel = channel;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_channel.IsEffectivelyPaused);
            }

            return new IsEffectivelyPausedSubscription(_channel, observer);
        }

        private sealed class IsEffectivelyPausedSubscription : IDisposable
        {
            private TimeChannel? _channel;
            private Action<bool>? _handler;

            public IsEffectivelyPausedSubscription(TimeChannel channel, Observer<bool> observer)
            {
                _channel = channel;
                _handler = observer.OnNext;
                channel.IsEffectivelyPausedChanged += _handler;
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
                    channel.IsEffectivelyPausedChanged -= handler;
                }
            }
        }
    }

    internal sealed class IsGloballyPausedObservable<TChannels> : Observable<bool>
        where TChannels : class, ITimeChannelSet, new()
    {
        private readonly Time<TChannels> _time;
        private readonly bool _replayCurrent;

        public IsGloballyPausedObservable(Time<TChannels> time, bool replayCurrent)
        {
            _time = time;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_time.IsGloballyPaused);
            }

            return new IsGloballyPausedSubscription(_time, observer);
        }

        private sealed class IsGloballyPausedSubscription : IDisposable
        {
            private Time<TChannels>? _time;
            private Action<bool>? _handler;

            public IsGloballyPausedSubscription(Time<TChannels> time, Observer<bool> observer)
            {
                _time = time;
                _handler = observer.OnNext;
                time.IsGloballyPausedChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var time = Interlocked.Exchange(ref _time, null);
                if (time is not null)
                {
                    time.IsGloballyPausedChanged -= handler;
                }
            }
        }
    }
}
