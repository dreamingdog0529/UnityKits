using System;
using System.Collections.Generic;
using System.Threading;
using R3;

namespace UnityKits.AssetLoading
{
    public static class AssetLoadingR3Extensions
    {
        public static Observable<AssetLoaderStats> ObserveStats(this IAssetLoader loader, bool replayCurrent = true)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderStatsObservable(loader, replayCurrent);
        }

        public static Observable<int> ObserveLoadedCount(this IAssetLoader loader, bool replayCurrent = true)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderCountObservable(loader, observeLoaded: true, replayCurrent);
        }

        public static Observable<int> ObservePendingCount(this IAssetLoader loader, bool replayCurrent = true)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderCountObservable(loader, observeLoaded: false, replayCurrent);
        }

        public static Observable<AssetLoadEvent> ObserveAssetLoaded(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoadedObservable(loader);
        }

        public static Observable<AssetReleaseEvent> ObserveAssetReleased(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetReleasedObservable(loader);
        }

        public static Observable<AssetLoadFailureEvent> ObserveLoadFailed(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoadFailedObservable(loader);
        }
    }

    internal sealed class AssetLoaderStatsObservable : Observable<AssetLoaderStats>
    {
        private readonly IAssetLoader _loader;
        private readonly bool _replayCurrent;

        public AssetLoaderStatsObservable(IAssetLoader loader, bool replayCurrent)
        {
            _loader = loader;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<AssetLoaderStats> observer)
        {
            var subscription = new Subscription(_loader, observer);
            if (!_replayCurrent)
            {
                return subscription;
            }

            if (!subscription.ReplayAndDrain(_loader.GetStats()))
            {
                return Disposable.Empty;
            }

            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private IAssetLoader? _loader;
            private readonly Observer<AssetLoaderStats> _observer;
            private readonly Action<AssetLoaderStats> _handler;
            private readonly object _gate = new();
            private bool _replaying;
            private Queue<AssetLoaderStats>? _buffered;

            public Subscription(IAssetLoader loader, Observer<AssetLoaderStats> observer)
            {
                _loader = loader;
                _observer = observer;
                _handler = OnStatsChanged;
                loader.StatsChanged += _handler;
            }

            public bool ReplayAndDrain(AssetLoaderStats initialValue)
            {
                lock (_gate)
                {
                    _replaying = true;
                }

                try
                {
                    _observer.OnNext(initialValue);
                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    while (true)
                    {
                        AssetLoaderStats next;
                        lock (_gate)
                        {
                            if (_buffered is null || _buffered.Count == 0)
                            {
                                _replaying = false;
                                return true;
                            }

                            next = _buffered.Dequeue();
                        }

                        _observer.OnNext(next);
                        if (_observer.IsDisposed)
                        {
                            Dispose();
                            return false;
                        }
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
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.StatsChanged -= _handler;
                }

                lock (_gate)
                {
                    _replaying = false;
                    _buffered?.Clear();
                }
            }

            private void OnStatsChanged(AssetLoaderStats stats)
            {
                lock (_gate)
                {
                    if (_loader is null)
                    {
                        return;
                    }

                    if (_replaying)
                    {
                        (_buffered ??= new Queue<AssetLoaderStats>()).Enqueue(stats);
                        return;
                    }
                }

                _observer.OnNext(stats);
            }
        }
    }

    internal sealed class AssetLoaderCountObservable : Observable<int>
    {
        private readonly IAssetLoader _loader;
        private readonly bool _observeLoaded;
        private readonly bool _replayCurrent;

        public AssetLoaderCountObservable(IAssetLoader loader, bool observeLoaded, bool replayCurrent)
        {
            _loader = loader;
            _observeLoaded = observeLoaded;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<int> observer)
        {
            var initialValue = _observeLoaded ? _loader.LoadedCount : _loader.PendingCount;
            var subscription = new Subscription(_loader, _observeLoaded, observer, initialValue);
            if (!_replayCurrent)
            {
                return subscription;
            }

            if (!subscription.ReplayAndDrain(initialValue))
            {
                return Disposable.Empty;
            }

            return subscription;
        }

        private sealed class Subscription : IDisposable
        {
            private IAssetLoader? _loader;
            private readonly bool _observeLoaded;
            private readonly Observer<int> _observer;
            private readonly Action<AssetLoaderStats> _handler;
            private readonly object _gate = new();
            private int _lastValue;
            private bool _replaying;
            private Queue<int>? _buffered;

            public Subscription(IAssetLoader loader, bool observeLoaded, Observer<int> observer, int initialValue)
            {
                _loader = loader;
                _observeLoaded = observeLoaded;
                _observer = observer;
                _lastValue = initialValue;
                _handler = OnStatsChanged;
                loader.StatsChanged += _handler;
            }

            public bool ReplayAndDrain(int initialValue)
            {
                lock (_gate)
                {
                    _replaying = true;
                }

                try
                {
                    _observer.OnNext(initialValue);
                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    while (true)
                    {
                        int next;
                        lock (_gate)
                        {
                            if (_buffered is null || _buffered.Count == 0)
                            {
                                _replaying = false;
                                return true;
                            }

                            next = _buffered.Dequeue();
                        }

                        _observer.OnNext(next);
                        if (_observer.IsDisposed)
                        {
                            Dispose();
                            return false;
                        }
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
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.StatsChanged -= _handler;
                }

                lock (_gate)
                {
                    _replaying = false;
                    _buffered?.Clear();
                }
            }

            private void OnStatsChanged(AssetLoaderStats stats)
            {
                var current = _observeLoaded ? stats.LoadedCount : stats.PendingCount;
                lock (_gate)
                {
                    if (_loader is null || current == _lastValue)
                    {
                        return;
                    }

                    _lastValue = current;
                    if (_replaying)
                    {
                        (_buffered ??= new Queue<int>()).Enqueue(current);
                        return;
                    }
                }

                _observer.OnNext(current);
            }
        }
    }

    internal sealed class AssetLoadedObservable : Observable<AssetLoadEvent>
    {
        private readonly IAssetLoader _loader;

        public AssetLoadedObservable(IAssetLoader loader)
        {
            _loader = loader;
        }

        protected override IDisposable SubscribeCore(Observer<AssetLoadEvent> observer)
        {
            return new Subscription(_loader, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IAssetLoader? _loader;
            private readonly Action<AssetLoadEvent> _handler;

            public Subscription(IAssetLoader loader, Observer<AssetLoadEvent> observer)
            {
                _loader = loader;
                _handler = observer.OnNext;
                loader.AssetLoaded += _handler;
            }

            public void Dispose()
            {
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.AssetLoaded -= _handler;
                }
            }
        }
    }

    internal sealed class AssetReleasedObservable : Observable<AssetReleaseEvent>
    {
        private readonly IAssetLoader _loader;

        public AssetReleasedObservable(IAssetLoader loader)
        {
            _loader = loader;
        }

        protected override IDisposable SubscribeCore(Observer<AssetReleaseEvent> observer)
        {
            return new Subscription(_loader, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IAssetLoader? _loader;
            private readonly Action<AssetReleaseEvent> _handler;

            public Subscription(IAssetLoader loader, Observer<AssetReleaseEvent> observer)
            {
                _loader = loader;
                _handler = observer.OnNext;
                loader.AssetReleased += _handler;
            }

            public void Dispose()
            {
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.AssetReleased -= _handler;
                }
            }
        }
    }

    internal sealed class AssetLoadFailedObservable : Observable<AssetLoadFailureEvent>
    {
        private readonly IAssetLoader _loader;

        public AssetLoadFailedObservable(IAssetLoader loader)
        {
            _loader = loader;
        }

        protected override IDisposable SubscribeCore(Observer<AssetLoadFailureEvent> observer)
        {
            return new Subscription(_loader, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IAssetLoader? _loader;
            private readonly Action<AssetLoadFailureEvent> _handler;

            public Subscription(IAssetLoader loader, Observer<AssetLoadFailureEvent> observer)
            {
                _loader = loader;
                _handler = observer.OnNext;
                loader.LoadFailed += _handler;
            }

            public void Dispose()
            {
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.LoadFailed -= _handler;
                }
            }
        }
    }
}
