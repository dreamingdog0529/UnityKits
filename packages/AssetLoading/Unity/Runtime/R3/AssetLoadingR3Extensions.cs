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

            return new AssetLoaderStatsObservable<AssetLoaderStats>(loader, static stats => stats, replayCurrent);
        }

        public static Observable<int> ObserveLoadedCount(this IAssetLoader loader, bool replayCurrent = true)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderStatsObservable<int>(loader, static stats => stats.LoadedCount, replayCurrent);
        }

        public static Observable<int> ObservePendingCount(this IAssetLoader loader, bool replayCurrent = true)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderStatsObservable<int>(loader, static stats => stats.PendingCount, replayCurrent);
        }

        public static Observable<AssetLoadEvent> ObserveAssetLoaded(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderEventObservable<AssetLoadEvent>(
                loader,
                static (source, handler) => source.AssetLoaded += handler,
                static (source, handler) => source.AssetLoaded -= handler
            );
        }

        public static Observable<AssetReleaseEvent> ObserveAssetReleased(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderEventObservable<AssetReleaseEvent>(
                loader,
                static (source, handler) => source.AssetReleased += handler,
                static (source, handler) => source.AssetReleased -= handler
            );
        }

        public static Observable<AssetLoadFailureEvent> ObserveLoadFailed(this IAssetLoader loader)
        {
            if (loader is null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            return new AssetLoaderEventObservable<AssetLoadFailureEvent>(
                loader,
                static (source, handler) => source.LoadFailed += handler,
                static (source, handler) => source.LoadFailed -= handler
            );
        }
    }

    internal abstract class SerializedSubscription<T> : IDisposable
    {
        private readonly Observer<T> _observer;
        private readonly bool _distinctUntilChanged;
        private readonly object _gate = new();
        private Queue<T>? _queue;
        private bool _draining;
        private bool _disposed;
        private bool _hasLastValue;
        private T _lastValue = default!;

        protected SerializedSubscription(Observer<T> observer, bool distinctUntilChanged, bool startBuffering)
        {
            _observer = observer;
            _distinctUntilChanged = distinctUntilChanged;
            _draining = startBuffering;
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _queue?.Clear();
            }

            Unsubscribe();
        }

        protected abstract void Unsubscribe();

        protected void EnqueueAndDrain(T value)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (_draining)
                {
                    (_queue ??= new Queue<T>()).Enqueue(value);
                    return;
                }

                if (_distinctUntilChanged && _hasLastValue && EqualityComparer<T>.Default.Equals(value, _lastValue))
                {
                    return;
                }

                _hasLastValue = true;
                _lastValue = value;
                _draining = true;
            }

            DrainLoop(hasFirst: true, firstValue: value);
        }

        protected bool CompleteInitialBuffering(T snapshot, bool replayCurrent)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    _draining = false;
                    return false;
                }

                var hasBuffered = _queue is not null && _queue.Count > 0;
                if (replayCurrent)
                {
                    // 登録直後からスナップショット取得までに既に届いたイベントがある場合、
                    // snapshot を先頭に挿入すると時系列が逆転するため到着済みキューをそのまま流す。
                    if (!hasBuffered)
                    {
                        (_queue ??= new Queue<T>()).Enqueue(snapshot);
                    }
                }
                else if (!hasBuffered)
                {
                    _hasLastValue = true;
                    _lastValue = snapshot;
                    _draining = false;
                    return true;
                }
            }

            return DrainLoop(hasFirst: false, firstValue: default!);
        }

        private bool DrainLoop(bool hasFirst, T firstValue)
        {
            var hasCurrent = hasFirst;
            var current = firstValue;
            var releasedDraining = false;

            try
            {
                while (true)
                {
                    if (!hasCurrent)
                    {
                        lock (_gate)
                        {
                            if (_disposed || _queue is null || _queue.Count == 0)
                            {
                                _draining = false;
                                releasedDraining = true;
                                return !_disposed;
                            }

                            var found = false;
                            while (_queue.Count > 0)
                            {
                                var candidate = _queue.Dequeue();
                                if (
                                    _distinctUntilChanged
                                    && _hasLastValue
                                    && EqualityComparer<T>.Default.Equals(candidate, _lastValue)
                                )
                                {
                                    continue;
                                }

                                _hasLastValue = true;
                                _lastValue = candidate;
                                current = candidate;
                                found = true;
                                break;
                            }

                            if (!found)
                            {
                                _draining = false;
                                releasedDraining = true;
                                return true;
                            }
                        }
                    }

                    if (_observer.IsDisposed)
                    {
                        Dispose();
                        return false;
                    }

                    _observer.OnNext(current);
                    hasCurrent = false;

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
            finally
            {
                if (!releasedDraining)
                {
                    lock (_gate)
                    {
                        _draining = false;
                    }
                }
            }
        }
    }

    internal sealed class AssetLoaderStatsObservable<T> : Observable<T>
    {
        private readonly IAssetLoader _loader;
        private readonly Func<AssetLoaderStats, T> _selector;
        private readonly bool _replayCurrent;

        public AssetLoaderStatsObservable(IAssetLoader loader, Func<AssetLoaderStats, T> selector, bool replayCurrent)
        {
            _loader = loader;
            _selector = selector;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            var subscription = new Subscription(_loader, _selector, observer);
            if (!subscription.Initialize(_replayCurrent))
            {
                return Disposable.Empty;
            }

            return subscription;
        }

        private sealed class Subscription : SerializedSubscription<T>
        {
            private IAssetLoader? _loader;
            private readonly Func<AssetLoaderStats, T> _selector;
            private readonly Action<AssetLoaderStats> _handler;

            public Subscription(IAssetLoader loader, Func<AssetLoaderStats, T> selector, Observer<T> observer)
                : base(observer, distinctUntilChanged: true, startBuffering: true)
            {
                _loader = loader;
                _selector = selector;
                _handler = OnStatsChanged;
                loader.StatsChanged += _handler;
            }

            public bool Initialize(bool replayCurrent)
            {
                T snapshot;
                try
                {
                    var loader = _loader;
                    if (loader is null)
                    {
                        return false;
                    }

                    snapshot = _selector(loader.GetStats());
                }
                catch
                {
                    Dispose();
                    throw;
                }

                return CompleteInitialBuffering(snapshot, replayCurrent);
            }

            protected override void Unsubscribe()
            {
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    loader.StatsChanged -= _handler;
                }
            }

            private void OnStatsChanged(AssetLoaderStats stats)
            {
                EnqueueAndDrain(_selector(stats));
            }
        }
    }

    internal sealed class AssetLoaderEventObservable<T> : Observable<T>
    {
        private readonly IAssetLoader _loader;
        private readonly Action<IAssetLoader, Action<T>> _subscribe;
        private readonly Action<IAssetLoader, Action<T>> _unsubscribe;

        public AssetLoaderEventObservable(
            IAssetLoader loader,
            Action<IAssetLoader, Action<T>> subscribe,
            Action<IAssetLoader, Action<T>> unsubscribe
        )
        {
            _loader = loader;
            _subscribe = subscribe;
            _unsubscribe = unsubscribe;
        }

        protected override IDisposable SubscribeCore(Observer<T> observer)
        {
            return new Subscription(_loader, observer, _subscribe, _unsubscribe);
        }

        private sealed class Subscription : SerializedSubscription<T>
        {
            private IAssetLoader? _loader;
            private readonly Action<IAssetLoader, Action<T>> _unsubscribe;
            private readonly Action<T> _handler;

            public Subscription(
                IAssetLoader loader,
                Observer<T> observer,
                Action<IAssetLoader, Action<T>> subscribe,
                Action<IAssetLoader, Action<T>> unsubscribe
            )
                : base(observer, distinctUntilChanged: false, startBuffering: false)
            {
                _loader = loader;
                _unsubscribe = unsubscribe;
                _handler = EnqueueAndDrain;
                subscribe(loader, _handler);
            }

            protected override void Unsubscribe()
            {
                var loader = Interlocked.Exchange(ref _loader, null);
                if (loader is not null)
                {
                    _unsubscribe(loader, _handler);
                }
            }
        }
    }
}
