using System;
using System.Threading;
using R3;

namespace UnityKits.Pooling
{
    internal sealed class PoolStatsObservable<T> : Observable<PoolStats>
        where T : class
    {
        private readonly ObjectPool<T> _pool;
        private readonly bool _replayCurrent;

        public PoolStatsObservable(ObjectPool<T> pool, bool replayCurrent)
        {
            _pool = pool;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<PoolStats> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_pool.GetStats());
            }

            return new Subscription(_pool, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private ObjectPool<T>? _pool;
            private Action<PoolStats>? _handler;

            public Subscription(ObjectPool<T> pool, Observer<PoolStats> observer)
            {
                _pool = pool;
                _handler = observer.OnNext;
                pool.StatsChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var pool = Interlocked.Exchange(ref _pool, null);
                if (pool is not null)
                {
                    pool.StatsChanged -= handler;
                }
            }
        }
    }

    internal sealed class PoolCountObservable<T> : Observable<int>
        where T : class
    {
        private readonly ObjectPool<T> _pool;
        private readonly bool _observeActive;
        private readonly bool _replayCurrent;

        public PoolCountObservable(ObjectPool<T> pool, bool observeActive, bool replayCurrent)
        {
            _pool = pool;
            _observeActive = observeActive;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<int> observer)
        {
            var current = _observeActive ? _pool.CountActive : _pool.CountInactive;
            if (_replayCurrent)
            {
                observer.OnNext(current);
            }

            return new Subscription(_pool, _observeActive, current, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private ObjectPool<T>? _pool;
            private Action<PoolStats>? _handler;
            private readonly bool _observeActive;
            private readonly Observer<int> _observer;
            private int _lastValue;

            public Subscription(ObjectPool<T> pool, bool observeActive, int initialValue, Observer<int> observer)
            {
                _pool = pool;
                _observeActive = observeActive;
                _lastValue = initialValue;
                _observer = observer;
                _handler = OnStatsChanged;
                pool.StatsChanged += _handler;
            }

            private void OnStatsChanged(PoolStats stats)
            {
                var next = _observeActive ? stats.CountActive : stats.CountInactive;
                if (next == _lastValue)
                {
                    return;
                }

                _lastValue = next;
                _observer.OnNext(next);
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var pool = Interlocked.Exchange(ref _pool, null);
                if (pool is not null)
                {
                    pool.StatsChanged -= handler;
                }
            }
        }
    }

    internal sealed class PoolItemEventObservable<T> : Observable<T>
        where T : class
    {
        private readonly ObjectPool<T> _pool;
        private readonly bool _observeRented;

        public PoolItemEventObservable(ObjectPool<T> pool, bool observeRented)
        {
            _pool = pool;
            _observeRented = observeRented;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            return new Subscription(_pool, _observeRented, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private ObjectPool<T>? _pool;
            private Action<T>? _handler;
            private readonly bool _observeRented;

            public Subscription(ObjectPool<T> pool, bool observeRented, Observer<T> observer)
            {
                _pool = pool;
                _observeRented = observeRented;
                _handler = observer.OnNext;
                if (_observeRented)
                {
                    pool.Rented += _handler;
                }
                else
                {
                    pool.Returned += _handler;
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var pool = Interlocked.Exchange(ref _pool, null);
                if (pool is not null)
                {
                    if (_observeRented)
                    {
                        pool.Rented -= handler;
                    }
                    else
                    {
                        pool.Returned -= handler;
                    }
                }
            }
        }
    }
}
