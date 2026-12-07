using System;
using System.Threading;
using R3;

namespace UnityKits.Graphics
{
    // コア側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class GraphicsPropertyObservable<T> : Observable<T>
    {
        private readonly IGraphicsService _graphics;
        private readonly Func<IGraphicsService, T> _getter;
        private readonly Action<IGraphicsService, Action<T>> _subscribe;
        private readonly Action<IGraphicsService, Action<T>> _unsubscribe;
        private readonly bool _replayCurrent;

        public GraphicsPropertyObservable(
            IGraphicsService graphics,
            Func<IGraphicsService, T> getter,
            Action<IGraphicsService, Action<T>> subscribe,
            Action<IGraphicsService, Action<T>> unsubscribe,
            bool replayCurrent
        )
        {
            _graphics = graphics;
            _getter = getter;
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_getter(_graphics));
            }

            return new Subscription(_graphics, _subscribe, _unsubscribe, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IGraphicsService? _graphics;
            private Action<IGraphicsService, Action<T>>? _unsubscribe;
            private Action<T>? _handler;

            public Subscription(
                IGraphicsService graphics,
                Action<IGraphicsService, Action<T>> subscribe,
                Action<IGraphicsService, Action<T>> unsubscribe,
                Observer<T> observer
            )
            {
                _graphics = graphics;
                _unsubscribe = unsubscribe;
                _handler = observer.OnNext;
                subscribe(graphics, _handler);
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var graphics = Interlocked.Exchange(ref _graphics, null);
                var unsubscribe = Interlocked.Exchange(ref _unsubscribe, null);
                if (graphics is not null && unsubscribe is not null)
                {
                    unsubscribe(graphics, handler);
                }
            }
        }
    }

    internal sealed class ResolutionDimensionObservable : Observable<int>
    {
        private readonly IGraphicsService _graphics;
        private readonly Func<DisplayResolution, int> _selector;
        private readonly bool _replayCurrent;

        public ResolutionDimensionObservable(
            IGraphicsService graphics,
            Func<DisplayResolution, int> selector,
            bool replayCurrent
        )
        {
            _graphics = graphics;
            _selector = selector;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<int> observer)
        {
            var initial = _selector(_graphics.Resolution);
            if (_replayCurrent)
            {
                observer.OnNext(initial);
            }

            return new Subscription(_graphics, _selector, initial, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IGraphicsService? _graphics;
            private Action<DisplayResolution>? _handler;

            public Subscription(
                IGraphicsService graphics,
                Func<DisplayResolution, int> selector,
                int initialValue,
                Observer<int> observer
            )
            {
                var lastValue = initialValue;
                _graphics = graphics;
                _handler = resolution =>
                {
                    var current = selector(resolution);
                    if (current != lastValue)
                    {
                        lastValue = current;
                        observer.OnNext(current);
                    }
                };
                graphics.ResolutionChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var graphics = Interlocked.Exchange(ref _graphics, null);
                if (graphics is not null)
                {
                    graphics.ResolutionChanged -= handler;
                }
            }
        }
    }
}
