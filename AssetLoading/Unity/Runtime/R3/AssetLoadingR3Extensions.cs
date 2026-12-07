using System;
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
            if (_replayCurrent)
            {
                observer.OnNext(_loader.GetStats());
            }

            Action<AssetLoaderStats> handler = observer.OnNext;
            _loader.StatsChanged += handler;
            return new UnsubscribeAction(() => _loader.StatsChanged -= handler);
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
            var lastValue = _observeLoaded ? _loader.LoadedCount : _loader.PendingCount;
            if (_replayCurrent)
            {
                observer.OnNext(lastValue);
            }

            Action<AssetLoaderStats> handler = stats =>
            {
                var current = _observeLoaded ? stats.LoadedCount : stats.PendingCount;
                if (current == lastValue)
                {
                    return;
                }

                lastValue = current;
                observer.OnNext(current);
            };

            _loader.StatsChanged += handler;
            return new UnsubscribeAction(() => _loader.StatsChanged -= handler);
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
            Action<AssetLoadEvent> handler = observer.OnNext;
            _loader.AssetLoaded += handler;
            return new UnsubscribeAction(() => _loader.AssetLoaded -= handler);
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
            Action<AssetReleaseEvent> handler = observer.OnNext;
            _loader.AssetReleased += handler;
            return new UnsubscribeAction(() => _loader.AssetReleased -= handler);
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
            Action<AssetLoadFailureEvent> handler = observer.OnNext;
            _loader.LoadFailed += handler;
            return new UnsubscribeAction(() => _loader.LoadFailed -= handler);
        }
    }

    internal sealed class UnsubscribeAction : IDisposable
    {
        private Action? _unsubscribe;

        public UnsubscribeAction(Action unsubscribe)
        {
            _unsubscribe = unsubscribe;
        }

        public void Dispose()
        {
            var action = _unsubscribe;
            _unsubscribe = null;
            action?.Invoke();
        }
    }
}
