using System;
using System.Threading;
using R3;

namespace UnityKits.Firebase.Core
{
    public static class FirebaseCoreR3Extensions
    {
        public static Observable<FirebaseInitState> ObserveState(this IFirebaseCore core, bool replayCurrent = true)
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            return new FirebaseStateObservable(core, replayCurrent);
        }

        public static Observable<bool> ObserveIsReady(this IFirebaseCore core, bool replayCurrent = true)
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            return new FirebaseIsReadyObservable(core, replayCurrent);
        }

        public static Observable<FirebaseCoreStats> ObserveStats(this IFirebaseCore core, bool replayCurrent = true)
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            return new FirebaseStatsObservable(core, replayCurrent);
        }

        public static Observable<FirebaseInitResult> ObserveInitialized(this IFirebaseCore core)
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            return new FirebaseInitializedObservable(core);
        }

        public static Observable<FirebaseInitResult> ObserveInitializationFailed(this IFirebaseCore core)
        {
            if (core is null)
            {
                throw new ArgumentNullException(nameof(core));
            }

            return new FirebaseInitializationFailedObservable(core);
        }
    }

    internal sealed class FirebaseStateObservable : Observable<FirebaseInitState>
    {
        private readonly IFirebaseCore _core;
        private readonly bool _replayCurrent;

        public FirebaseStateObservable(IFirebaseCore core, bool replayCurrent)
        {
            _core = core;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<FirebaseInitState> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_core.State);
            }

            Action<FirebaseInitState> handler = observer.OnNext;
            _core.StateChanged += handler;
            return new UnsubscribeAction(() => _core.StateChanged -= handler);
        }
    }

    internal sealed class FirebaseIsReadyObservable : Observable<bool>
    {
        private readonly IFirebaseCore _core;
        private readonly bool _replayCurrent;

        public FirebaseIsReadyObservable(IFirebaseCore core, bool replayCurrent)
        {
            _core = core;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            var lastValue = _core.IsReady;
            if (_replayCurrent)
            {
                observer.OnNext(lastValue);
            }

            Action<FirebaseInitState> handler = state =>
            {
                var isReady = state == FirebaseInitState.Ready;
                if (isReady == lastValue)
                {
                    return;
                }

                lastValue = isReady;
                observer.OnNext(isReady);
            };

            _core.StateChanged += handler;
            return new UnsubscribeAction(() => _core.StateChanged -= handler);
        }
    }

    internal sealed class FirebaseStatsObservable : Observable<FirebaseCoreStats>
    {
        private readonly IFirebaseCore _core;
        private readonly bool _replayCurrent;

        public FirebaseStatsObservable(IFirebaseCore core, bool replayCurrent)
        {
            _core = core;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<FirebaseCoreStats> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_core.GetStats());
            }

            Action<FirebaseCoreStats> handler = observer.OnNext;
            _core.StatsChanged += handler;
            return new UnsubscribeAction(() => _core.StatsChanged -= handler);
        }
    }

    internal sealed class FirebaseInitializedObservable : Observable<FirebaseInitResult>
    {
        private readonly IFirebaseCore _core;

        public FirebaseInitializedObservable(IFirebaseCore core)
        {
            _core = core;
        }

        protected override IDisposable SubscribeCore(Observer<FirebaseInitResult> observer)
        {
            Action<FirebaseInitResult> handler = observer.OnNext;
            _core.Initialized += handler;
            return new UnsubscribeAction(() => _core.Initialized -= handler);
        }
    }

    internal sealed class FirebaseInitializationFailedObservable : Observable<FirebaseInitResult>
    {
        private readonly IFirebaseCore _core;

        public FirebaseInitializationFailedObservable(IFirebaseCore core)
        {
            _core = core;
        }

        protected override IDisposable SubscribeCore(Observer<FirebaseInitResult> observer)
        {
            Action<FirebaseInitResult> handler = observer.OnNext;
            _core.InitializationFailed += handler;
            return new UnsubscribeAction(() => _core.InitializationFailed -= handler);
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
            Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
        }
    }
}
