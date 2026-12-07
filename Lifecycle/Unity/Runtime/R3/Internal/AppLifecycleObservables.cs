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
                observer.OnNext(_lifecycle.IsPaused);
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

                var lifecycle = Interlocked.Exchange(ref _lifecycle, null);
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
                observer.OnNext(_lifecycle.IsFocused);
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

                var lifecycle = Interlocked.Exchange(ref _lifecycle, null);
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
            private Action? _handler;

            public LowMemorySubscription(IAppLifecycle lifecycle, Observer<Unit> observer)
            {
                _lifecycle = lifecycle;
                _handler = () => observer.OnNext(Unit.Default);
                lifecycle.LowMemory += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = Interlocked.Exchange(ref _lifecycle, null);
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

                observer.OnCompleted(Result.Success);
                return NullDisposable.Instance;
            }

            return new QuittingSubscription(_lifecycle, observer);
        }

        private sealed class QuittingSubscription : IDisposable
        {
            private IAppLifecycle? _lifecycle;
            private Action? _handler;

            public QuittingSubscription(IAppLifecycle lifecycle, Observer<Unit> observer)
            {
                _lifecycle = lifecycle;
                _handler = () =>
                {
                    observer.OnNext(Unit.Default);
                    observer.OnCompleted(Result.Success);
                };
                lifecycle.Quitting += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var lifecycle = Interlocked.Exchange(ref _lifecycle, null);
                if (lifecycle is not null)
                {
                    lifecycle.Quitting -= handler;
                }
            }
        }

        private sealed class NullDisposable : IDisposable
        {
            public static readonly NullDisposable Instance = new();

            public void Dispose() { }
        }
    }
}
