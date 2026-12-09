using System;
using System.Collections.Generic;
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
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

            if (!_replayCurrent)
            {
                return new Subscription(_pool, observer, deferNotifications: false);
            }

            var initialStats = _pool.GetStats();
            var subscription = new Subscription(_pool, observer, deferNotifications: true);
            try
            {
                observer.OnNext(initialStats);
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                subscription.FlushPending();
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }

        private sealed class Subscription : IDisposable
        {
            private ObjectPool<T>? _pool;
            private Action<PoolStats>? _handler;
            private readonly Observer<PoolStats> _observer;
            private Queue<PoolStats>? _pending;
            private bool _replaying;

            public Subscription(ObjectPool<T> pool, Observer<PoolStats> observer, bool deferNotifications)
            {
                _pool = pool;
                _observer = observer;
                _replaying = deferNotifications;
                _handler = OnStatsChanged;
                pool.StatsChanged += _handler;
            }

            private void OnStatsChanged(PoolStats stats)
            {
                if (_handler is null || _observer.IsDisposed)
                {
                    return;
                }

                if (_replaying)
                {
                    _pending ??= new Queue<PoolStats>();
                    _pending.Enqueue(stats);
                    return;
                }

                _observer.OnNext(stats);
            }

            public void FlushPending()
            {
                try
                {
                    while (_pending is not null && _pending.Count > 0)
                    {
                        if (_handler is null || _observer.IsDisposed)
                        {
                            return;
                        }

                        var next = _pending.Dequeue();
                        _observer.OnNext(next);
                    }
                }
                finally
                {
                    _pending?.Clear();
                    _replaying = false;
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
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

            var current = _observeActive ? _pool.CountActive : _pool.CountInactive;
            if (!_replayCurrent)
            {
                return new Subscription(_pool, _observeActive, current, observer, deferNotifications: false);
            }

            var subscription = new Subscription(_pool, _observeActive, current, observer, deferNotifications: true);
            try
            {
                observer.OnNext(current);
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                subscription.FlushPending();
                if (observer.IsDisposed)
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }

        private sealed class Subscription : IDisposable
        {
            private ObjectPool<T>? _pool;
            private Action<PoolStats>? _handler;
            private readonly bool _observeActive;
            private readonly Observer<int> _observer;
            private Queue<int>? _pending;
            private int _lastValue;
            private bool _replaying;

            public Subscription(
                ObjectPool<T> pool,
                bool observeActive,
                int initialValue,
                Observer<int> observer,
                bool deferNotifications
            )
            {
                _pool = pool;
                _observeActive = observeActive;
                _lastValue = initialValue;
                _observer = observer;
                _replaying = deferNotifications;
                _handler = OnStatsChanged;
                pool.StatsChanged += _handler;
            }

            private void OnStatsChanged(PoolStats stats)
            {
                if (_handler is null || _observer.IsDisposed)
                {
                    return;
                }

                var next = _observeActive ? stats.CountActive : stats.CountInactive;
                if (next == _lastValue)
                {
                    return;
                }

                _lastValue = next;
                if (_replaying)
                {
                    _pending ??= new Queue<int>();
                    _pending.Enqueue(next);
                    return;
                }

                _observer.OnNext(next);
            }

            public void FlushPending()
            {
                try
                {
                    while (_pending is not null && _pending.Count > 0)
                    {
                        if (_handler is null || _observer.IsDisposed)
                        {
                            return;
                        }

                        var next = _pending.Dequeue();
                        _observer.OnNext(next);
                    }
                }
                finally
                {
                    _pending?.Clear();
                    _replaying = false;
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
            if (observer.IsDisposed)
            {
                return Disposable.Empty;
            }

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
