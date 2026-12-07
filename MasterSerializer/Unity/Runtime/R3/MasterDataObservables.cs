using System;
using R3;

namespace UnityKits.MasterSerializer
{
    internal sealed class IsLoadedObservable : Observable<bool>
    {
        private readonly IMasterDataProvider _provider;
        private readonly bool _replayCurrent;

        public IsLoadedObservable(IMasterDataProvider provider, bool replayCurrent)
        {
            _provider = provider;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_provider.IsLoaded);
            }

            Action<bool> handler = observer.OnNext;
            _provider.IsLoadedChanged += handler;
            return new Subscription(_provider, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private IMasterDataProvider? _provider;
            private Action<bool>? _handler;

            public Subscription(IMasterDataProvider provider, Action<bool> handler)
            {
                _provider = provider;
                _handler = handler;
            }

            public void Dispose()
            {
                var provider = _provider;
                var handler = _handler;
                if (provider == null || handler == null)
                {
                    return;
                }

                _provider = null;
                _handler = null;
                provider.IsLoadedChanged -= handler;
            }
        }
    }

    internal sealed class DatabaseObservable<TDatabase> : Observable<TDatabase>
        where TDatabase : class
    {
        private readonly IMasterDataProvider<TDatabase> _provider;
        private readonly bool _replayCurrent;

        public DatabaseObservable(IMasterDataProvider<TDatabase> provider, bool replayCurrent)
        {
            _provider = provider;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<TDatabase> observer)
        {
            if (_replayCurrent && _provider.TryGetDatabase(out var current))
            {
                observer.OnNext(current);
            }

            Action<MasterDataLoadedEventArgs<TDatabase>> handler = args => observer.OnNext(args.Database);
            _provider.Loaded += handler;
            return new Subscription(_provider, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private IMasterDataProvider<TDatabase>? _provider;
            private Action<MasterDataLoadedEventArgs<TDatabase>>? _handler;

            public Subscription(
                IMasterDataProvider<TDatabase> provider,
                Action<MasterDataLoadedEventArgs<TDatabase>> handler
            )
            {
                _provider = provider;
                _handler = handler;
            }

            public void Dispose()
            {
                var provider = _provider;
                var handler = _handler;
                if (provider == null || handler == null)
                {
                    return;
                }

                _provider = null;
                _handler = null;
                provider.Loaded -= handler;
            }
        }
    }

    internal sealed class LoadedObservable<TDatabase> : Observable<MasterDataLoadedEventArgs<TDatabase>>
        where TDatabase : class
    {
        private readonly IMasterDataProvider<TDatabase> _provider;

        public LoadedObservable(IMasterDataProvider<TDatabase> provider)
        {
            _provider = provider;
        }

        protected override IDisposable SubscribeCore(Observer<MasterDataLoadedEventArgs<TDatabase>> observer)
        {
            Action<MasterDataLoadedEventArgs<TDatabase>> handler = observer.OnNext;
            _provider.Loaded += handler;
            return new Subscription(_provider, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private IMasterDataProvider<TDatabase>? _provider;
            private Action<MasterDataLoadedEventArgs<TDatabase>>? _handler;

            public Subscription(
                IMasterDataProvider<TDatabase> provider,
                Action<MasterDataLoadedEventArgs<TDatabase>> handler
            )
            {
                _provider = provider;
                _handler = handler;
            }

            public void Dispose()
            {
                var provider = _provider;
                var handler = _handler;
                if (provider == null || handler == null)
                {
                    return;
                }

                _provider = null;
                _handler = null;
                provider.Loaded -= handler;
            }
        }
    }

    internal sealed class LoadFailedObservable : Observable<MasterDataLoadFailedEventArgs>
    {
        private readonly IMasterDataProvider _provider;

        public LoadFailedObservable(IMasterDataProvider provider)
        {
            _provider = provider;
        }

        protected override IDisposable SubscribeCore(Observer<MasterDataLoadFailedEventArgs> observer)
        {
            Action<MasterDataLoadFailedEventArgs> handler = observer.OnNext;
            _provider.LoadFailed += handler;
            return new Subscription(_provider, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private IMasterDataProvider? _provider;
            private Action<MasterDataLoadFailedEventArgs>? _handler;

            public Subscription(IMasterDataProvider provider, Action<MasterDataLoadFailedEventArgs> handler)
            {
                _provider = provider;
                _handler = handler;
            }

            public void Dispose()
            {
                var provider = _provider;
                var handler = _handler;
                if (provider == null || handler == null)
                {
                    return;
                }

                _provider = null;
                _handler = null;
                provider.LoadFailed -= handler;
            }
        }
    }

    internal sealed class UnloadedObservable : Observable<Unit>
    {
        private readonly IMasterDataProvider _provider;

        public UnloadedObservable(IMasterDataProvider provider)
        {
            _provider = provider;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer)
        {
            Action handler = () => observer.OnNext(Unit.Default);
            _provider.Unloaded += handler;
            return new Subscription(_provider, handler);
        }

        private sealed class Subscription : IDisposable
        {
            private IMasterDataProvider? _provider;
            private Action? _handler;

            public Subscription(IMasterDataProvider provider, Action handler)
            {
                _provider = provider;
                _handler = handler;
            }

            public void Dispose()
            {
                var provider = _provider;
                var handler = _handler;
                if (provider == null || handler == null)
                {
                    return;
                }

                _provider = null;
                _handler = null;
                provider.Unloaded -= handler;
            }
        }
    }
}
