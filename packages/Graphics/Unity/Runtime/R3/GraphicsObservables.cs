using System;
using System.Collections.Generic;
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
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

            var subscription = new Subscription(
                _graphics,
                _subscribe,
                _unsubscribe,
                observer,
                isReplaying: _replayCurrent
            );

            if (!_replayCurrent)
            {
                return subscription;
            }

            T initial;
            try
            {
                initial = _getter(_graphics);
            }
            catch
            {
                subscription.Dispose();
                throw;
            }

            return subscription.ReplayAndDrain(initial) ? subscription : Disposable.Empty;
        }

        private sealed class Subscription : IDisposable
        {
            private IGraphicsService? _graphics;
            private Action<IGraphicsService, Action<T>>? _unsubscribe;
            private Action<T>? _handler;
            private Observer<T>? _observer;
            private Queue<T>? _pending;
            private bool _isReplaying;

            public Subscription(
                IGraphicsService graphics,
                Action<IGraphicsService, Action<T>> subscribe,
                Action<IGraphicsService, Action<T>> unsubscribe,
                Observer<T> observer,
                bool isReplaying
            )
            {
                _graphics = graphics;
                _unsubscribe = unsubscribe;
                _observer = observer;
                _isReplaying = isReplaying;
                _handler = OnValueChanged;
                subscribe(graphics, _handler);
            }

            public bool ReplayAndDrain(T initial)
            {
                try
                {
                    var observer = _observer;
                    if (observer is null || observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    observer.OnNext(initial);

                    while (true)
                    {
                        observer = _observer;
                        if (observer is null || observer.IsDisposed)
                        {
                            Dispose();
                            return false;
                        }

                        if (_pending is null || _pending.Count == 0)
                        {
                            _isReplaying = false;
                            return true;
                        }

                        var next = _pending.Dequeue();
                        observer.OnNext(next);
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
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
                _observer = null;
                _pending?.Clear();
                _pending = null;
                _isReplaying = false;

                if (graphics is not null && unsubscribe is not null)
                {
                    unsubscribe(graphics, handler);
                }
            }

            private void OnValueChanged(T value)
            {
                var observer = _observer;
                if (observer is null)
                {
                    return;
                }

                if (_isReplaying)
                {
                    if (!observer.IsDisposed)
                    {
                        (_pending ??= new Queue<T>()).Enqueue(value);
                    }

                    return;
                }

                observer.OnNext(value);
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
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

            var subscription = new Subscription(_graphics, _selector, observer, isReplaying: _replayCurrent);

            if (!_replayCurrent)
            {
                return subscription;
            }

            return subscription.ReplayAndDrain() ? subscription : Disposable.Empty;
        }

        private sealed class Subscription : IDisposable
        {
            private IGraphicsService? _graphics;
            private Func<DisplayResolution, int>? _selector;
            private Observer<int>? _observer;
            private Action<DisplayResolution>? _handler;
            private Queue<int>? _pending;
            private int _lastValue;
            private bool _isReplaying;

            public Subscription(
                IGraphicsService graphics,
                Func<DisplayResolution, int> selector,
                Observer<int> observer,
                bool isReplaying
            )
            {
                _graphics = graphics;
                _selector = selector;
                _observer = observer;
                _isReplaying = isReplaying;
                _handler = OnResolutionChanged;
                graphics.ResolutionChanged += _handler;

                try
                {
                    _lastValue = selector(graphics.Resolution);
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public bool ReplayAndDrain()
            {
                try
                {
                    var observer = _observer;
                    if (observer is null || observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    observer.OnNext(_lastValue);

                    while (true)
                    {
                        observer = _observer;
                        if (observer is null || observer.IsDisposed)
                        {
                            Dispose();
                            return false;
                        }

                        if (_pending is null || _pending.Count == 0)
                        {
                            _isReplaying = false;
                            return true;
                        }

                        var next = _pending.Dequeue();
                        observer.OnNext(next);
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var graphics = Interlocked.Exchange(ref _graphics, null);
                _selector = null;
                _observer = null;
                _pending?.Clear();
                _pending = null;
                _isReplaying = false;

                if (graphics is not null)
                {
                    graphics.ResolutionChanged -= handler;
                }
            }

            private void OnResolutionChanged(DisplayResolution resolution)
            {
                var observer = _observer;
                var selector = _selector;
                if (observer is null || selector is null)
                {
                    return;
                }

                var current = selector(resolution);
                if (current == _lastValue)
                {
                    return;
                }

                _lastValue = current;

                if (_isReplaying)
                {
                    if (!observer.IsDisposed)
                    {
                        (_pending ??= new Queue<int>()).Enqueue(current);
                    }

                    return;
                }

                observer.OnNext(current);
            }
        }
    }

    internal sealed class QualityLevelNameObservable : Observable<string?>
    {
        private readonly IGraphicsService _graphics;
        private readonly bool _replayCurrent;

        public QualityLevelNameObservable(IGraphicsService graphics, bool replayCurrent)
        {
            _graphics = graphics;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<string?> observer)
        {
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

            var subscription = new Subscription(_graphics, observer, isReplaying: _replayCurrent);

            if (!_replayCurrent)
            {
                return subscription;
            }

            return subscription.ReplayAndDrain() ? subscription : Disposable.Empty;
        }

        private sealed class Subscription : IDisposable
        {
            private IGraphicsService? _graphics;
            private Observer<string?>? _observer;
            private Action<int>? _handler;
            private Queue<string?>? _pending;
            private string? _lastValue;
            private bool _isReplaying;

            public Subscription(IGraphicsService graphics, Observer<string?> observer, bool isReplaying)
            {
                _graphics = graphics;
                _observer = observer;
                _isReplaying = isReplaying;
                _handler = OnQualityLevelChanged;
                graphics.QualityLevelChanged += _handler;

                try
                {
                    _lastValue = graphics.QualityLevelName;
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public bool ReplayAndDrain()
            {
                try
                {
                    var observer = _observer;
                    if (observer is null || observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    observer.OnNext(_lastValue);

                    while (true)
                    {
                        observer = _observer;
                        if (observer is null || observer.IsDisposed)
                        {
                            Dispose();
                            return false;
                        }

                        if (_pending is null || _pending.Count == 0)
                        {
                            _isReplaying = false;
                            return true;
                        }

                        var next = _pending.Dequeue();
                        observer.OnNext(next);
                    }
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var graphics = Interlocked.Exchange(ref _graphics, null);
                _observer = null;
                _lastValue = null;
                _pending?.Clear();
                _pending = null;
                _isReplaying = false;

                if (graphics is not null)
                {
                    graphics.QualityLevelChanged -= handler;
                }
            }

            private void OnQualityLevelChanged(int qualityLevel)
            {
                _ = qualityLevel;
                var graphics = _graphics;
                var observer = _observer;
                if (graphics is null || observer is null)
                {
                    return;
                }

                var current = graphics.QualityLevelName;
                if (string.Equals(current, _lastValue, StringComparison.Ordinal))
                {
                    return;
                }

                _lastValue = current;

                if (_isReplaying)
                {
                    if (!observer.IsDisposed)
                    {
                        (_pending ??= new Queue<string?>()).Enqueue(current);
                    }

                    return;
                }

                observer.OnNext(current);
            }
        }
    }
}
