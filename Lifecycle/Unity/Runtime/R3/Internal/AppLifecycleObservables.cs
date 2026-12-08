using System;
using System.Threading;
using R3;

namespace UnityKits.Lifecycle.R3
{
    // コア側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class IsPausedObservable : Observable<bool>
    {
        private readonly IAppLifecycle _lifecycle;
        private readonly bool _replayCurrent;

        public IsPausedObservable(IAppLifecycle lifecycle, bool replayCurrent)
        {
            _lifecycle = lifecycle;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                var current = _lifecycle.IsPaused;
                observer.OnNext(current);
                while (!observer.IsDisposed && _lifecycle.IsPaused != current)
                {
                    current = _lifecycle.IsPaused;
                    observer.OnNext(current);
                }

                if (observer.IsDisposed)
                {
                    return Disposable.Empty;
                }
            }

            return new IsPausedSubscription(_lifecycle, observer);
        }

        private sealed class IsPausedSubscription : IDisposable
        {
            private IAppLifecycle? _lifecycle;
            private Action<bool>? _handler;

            public IsPausedSubscription(IAppLifecycle lifecycle, Observer<bool> observer)
            {
                _lifecycle = lifecycle;
                _handler = observer.OnNext;
                lifecycle.IsPausedChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = _lifecycle;
                _lifecycle = null;
                if (lifecycle is not null)
                {
                    lifecycle.IsPausedChanged -= handler;
                }
            }
        }
    }

    internal sealed class IsFocusedObservable : Observable<bool>
    {
        private readonly IAppLifecycle _lifecycle;
        private readonly bool _replayCurrent;

        public IsFocusedObservable(IAppLifecycle lifecycle, bool replayCurrent)
        {
            _lifecycle = lifecycle;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                var current = _lifecycle.IsFocused;
                observer.OnNext(current);
                while (!observer.IsDisposed && _lifecycle.IsFocused != current)
                {
                    current = _lifecycle.IsFocused;
                    observer.OnNext(current);
                }

                if (observer.IsDisposed)
                {
                    return Disposable.Empty;
                }
            }

            return new IsFocusedSubscription(_lifecycle, observer);
        }

        private sealed class IsFocusedSubscription : IDisposable
        {
            private IAppLifecycle? _lifecycle;
            private Action<bool>? _handler;

            public IsFocusedSubscription(IAppLifecycle lifecycle, Observer<bool> observer)
            {
                _lifecycle = lifecycle;
                _handler = observer.OnNext;
                lifecycle.IsFocusedChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = _lifecycle;
                _lifecycle = null;
                if (lifecycle is not null)
                {
                    lifecycle.IsFocusedChanged -= handler;
                }
            }
        }
    }

    internal sealed class LowMemoryObservable : Observable<Unit>
    {
        private readonly IAppLifecycle _lifecycle;

        public LowMemoryObservable(IAppLifecycle lifecycle)
        {
            _lifecycle = lifecycle;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer)
        {
            return new LowMemorySubscription(_lifecycle, observer);
        }

        private sealed class LowMemorySubscription : IDisposable
        {
            private IAppLifecycle? _lifecycle;
            private Observer<Unit>? _observer;
            private Action? _handler;

            public LowMemorySubscription(IAppLifecycle lifecycle, Observer<Unit> observer)
            {
                _lifecycle = lifecycle;
                _observer = observer;
                _handler = OnLowMemory;
                lifecycle.LowMemory += _handler;
            }

            private void OnLowMemory()
            {
                _observer?.OnNext(Unit.Default);
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = _lifecycle;
                _lifecycle = null;
                _observer = null;
                if (lifecycle is not null)
                {
                    lifecycle.LowMemory -= handler;
                }
            }
        }
    }

    internal sealed class QuittingObservable : Observable<Unit>
    {
        private readonly IAppLifecycle _lifecycle;
        private readonly bool _replayCurrent;

        public QuittingObservable(IAppLifecycle lifecycle, bool replayCurrent)
        {
            _lifecycle = lifecycle;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<Unit> observer)
        {
            if (_lifecycle.IsQuitting)
            {
                if (_replayCurrent)
                {
                    observer.OnNext(Unit.Default);
                }

                if (!observer.IsDisposed)
                {
                    observer.OnCompleted(Result.Success);
                }

                return Disposable.Empty;
            }

            return new QuittingSubscription(_lifecycle, observer);
        }

        private sealed class QuittingSubscription : IDisposable
        {
            private IAppLifecycle? _lifecycle;
            private Observer<Unit>? _observer;
            private Action? _handler;

            public QuittingSubscription(IAppLifecycle lifecycle, Observer<Unit> observer)
            {
                _lifecycle = lifecycle;
                _observer = observer;
                _handler = OnQuitting;
                lifecycle.Quitting += _handler;
            }

            private void OnQuitting()
            {
                var observer = _observer;
                Dispose();
                if (observer is null || observer.IsDisposed)
                {
                    return;
                }

                observer.OnNext(Unit.Default);
                if (!observer.IsDisposed)
                {
                    observer.OnCompleted(Result.Success);
                }
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = _lifecycle;
                _lifecycle = null;
                _observer = null;
                if (lifecycle is not null)
                {
                    lifecycle.Quitting -= handler;
                }
            }
        }
    }
}
