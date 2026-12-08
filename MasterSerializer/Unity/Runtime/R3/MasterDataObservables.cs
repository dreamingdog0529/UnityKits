using System;
using System.Collections.Generic;
using System.Threading;
using R3;

namespace UnityKits.MasterSerializer
{
    internal sealed class ProviderSubscription : IDisposable
    {
        private Action? _unsubscribe;

        public ProviderSubscription(Action unsubscribe)
        {
            _unsubscribe = unsubscribe;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
        }
    }

    internal sealed class SerializedEventStream<T> : IDisposable
    {
        private readonly object _gate = new();
        private readonly Queue<T> _queue = new();
        private readonly Observer<T> _observer;
        private readonly ProviderSubscription _subscription;
        private bool _replaying;
        private bool _draining;
        private bool _disposed;

        public SerializedEventStream(Observer<T> observer, Action unsubscribe, bool replayCurrent)
        {
            _observer = observer;
            _replaying = replayCurrent;
            _subscription = new ProviderSubscription(() =>
            {
                lock (_gate)
                {
                    _disposed = true;
                    _queue.Clear();
                }

                unsubscribe();
            });
        }

        public void OnEvent(T value)
        {
            lock (_gate)
            {
                if (_disposed || _observer.IsDisposed)
                {
                    return;
                }

                _queue.Enqueue(value);
                if (_replaying || _draining)
                {
                    return;
                }

                _draining = true;
            }

            Drain();
        }

        public IDisposable CompleteInitialReplay(bool hasInitialValue, T initialValue)
        {
            bool shouldDrain;
            lock (_gate)
            {
                if (_disposed || _observer.IsDisposed)
                {
                    _replaying = false;
                    _queue.Clear();
                    shouldDrain = false;
                }
                else
                {
                    if (hasInitialValue && _queue.Count == 0)
                    {
                        _queue.Enqueue(initialValue);
                    }

                    _replaying = false;
                    shouldDrain = !_draining && _queue.Count > 0;
                    if (shouldDrain)
                    {
                        _draining = true;
                    }
                }
            }

            if (shouldDrain)
            {
                try
                {
                    Drain();
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            if (_observer.IsDisposed)
            {
                Dispose();
                return Disposable.Empty;
            }

            return this;
        }

        public void Dispose()
        {
            _subscription.Dispose();
        }

        private void Drain()
        {
            while (true)
            {
                T next;
                bool shouldReturn = false;
                bool shouldDetach = false;

                lock (_gate)
                {
                    if (_disposed || _observer.IsDisposed)
                    {
                        _draining = false;
                        _queue.Clear();
                        shouldDetach = !_disposed;
                        shouldReturn = true;
                        next = default!;
                    }
                    else if (_queue.Count == 0)
                    {
                        _draining = false;
                        return;
                    }
                    else
                    {
                        next = _queue.Dequeue();
                    }
                }

                if (shouldReturn)
                {
                    if (shouldDetach)
                    {
                        Dispose();
                    }

                    return;
                }

                try
                {
                    _observer.OnNext(next);
                }
                catch
                {
                    lock (_gate)
                    {
                        _draining = false;
                    }

                    throw;
                }
            }
        }
    }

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
            if (!_replayCurrent)
            {
                Action<bool> handler = value =>
                {
                    if (!observer.IsDisposed)
                    {
                        observer.OnNext(value);
                    }
                };
                _provider.IsLoadedChanged += handler;
                return new ProviderSubscription(() => _provider.IsLoadedChanged -= handler);
            }

            Action<bool>? subscribedHandler = null;
            var stream = new SerializedEventStream<bool>(
                observer,
                () =>
                {
                    if (subscribedHandler != null)
                    {
                        _provider.IsLoadedChanged -= subscribedHandler;
                    }
                },
                replayCurrent: true
            );
            subscribedHandler = stream.OnEvent;
            _provider.IsLoadedChanged += subscribedHandler;

            try
            {
                var current = _provider.IsLoaded;
                return stream.CompleteInitialReplay(hasInitialValue: true, current);
            }
            catch
            {
                stream.Dispose();
                throw;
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
            if (!_replayCurrent)
            {
                Action<MasterDataLoadedEventArgs<TDatabase>> handler = args =>
                {
                    if (!observer.IsDisposed)
                    {
                        observer.OnNext(args.Database);
                    }
                };
                _provider.Loaded += handler;
                return new ProviderSubscription(() => _provider.Loaded -= handler);
            }

            Action<MasterDataLoadedEventArgs<TDatabase>>? subscribedHandler = null;
            var stream = new SerializedEventStream<TDatabase>(
                observer,
                () =>
                {
                    if (subscribedHandler != null)
                    {
                        _provider.Loaded -= subscribedHandler;
                    }
                },
                replayCurrent: true
            );
            subscribedHandler = args => stream.OnEvent(args.Database);
            _provider.Loaded += subscribedHandler;

            try
            {
                var hasCurrent = _provider.TryGetDatabase(out var current);
                return stream.CompleteInitialReplay(hasCurrent, current!);
            }
            catch
            {
                stream.Dispose();
                throw;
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
            Action<MasterDataLoadedEventArgs<TDatabase>> handler = args =>
            {
                if (!observer.IsDisposed)
                {
                    observer.OnNext(args);
                }
            };
            _provider.Loaded += handler;
            return new ProviderSubscription(() => _provider.Loaded -= handler);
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
            Action<MasterDataLoadFailedEventArgs> handler = args =>
            {
                if (!observer.IsDisposed)
                {
                    observer.OnNext(args);
                }
            };
            _provider.LoadFailed += handler;
            return new ProviderSubscription(() => _provider.LoadFailed -= handler);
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
            Action handler = () =>
            {
                if (!observer.IsDisposed)
                {
                    observer.OnNext(Unit.Default);
                }
            };
            _provider.Unloaded += handler;
            return new ProviderSubscription(() => _provider.Unloaded -= handler);
        }
    }
}
