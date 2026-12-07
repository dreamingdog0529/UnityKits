using System;
using R3;

namespace UnityKits.Firebase.Crashlytics
{
    public static class CrashlyticsR3Extensions
    {
        public static Observable<CrashlyticsInitializationState> ObserveState(
            this CrashlyticsCoordinator coordinator,
            bool replayCurrent = true
        )
        {
            if (coordinator is null)
                throw new ArgumentNullException(nameof(coordinator));

            return new EventObservable<CrashlyticsInitializationState>(
                () => coordinator.State,
                h => coordinator.StateChanged += h,
                h => coordinator.StateChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveIsInitialized(
            this CrashlyticsCoordinator coordinator,
            bool replayCurrent = true
        )
        {
            if (coordinator is null)
                throw new ArgumentNullException(nameof(coordinator));

            return new DerivedEventObservable<CrashlyticsInitializationState, bool>(
                () => coordinator.IsInitialized,
                state => state == CrashlyticsInitializationState.Succeeded,
                h => coordinator.StateChanged += h,
                h => coordinator.StateChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveCollectionEnabled(this ICrashReporter reporter, bool replayCurrent = true)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            return new EventObservable<bool>(
                () => reporter.CollectionEnabled,
                h => reporter.CollectionEnabledChanged += h,
                h => reporter.CollectionEnabledChanged -= h,
                replayCurrent
            );
        }

        public static Observable<bool> ObserveReportUncaughtExceptionsAsFatal(
            this ICrashReporter reporter,
            bool replayCurrent = true
        )
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));

            return new EventObservable<bool>(
                () => reporter.ReportUncaughtExceptionsAsFatal,
                h => reporter.ReportUncaughtExceptionsAsFatalChanged += h,
                h => reporter.ReportUncaughtExceptionsAsFatalChanged -= h,
                replayCurrent
            );
        }

        private sealed class EventObservable<T> : Observable<T>
        {
            private readonly Func<T> _getter;
            private readonly Action<Action<T>> _subscribe;
            private readonly Action<Action<T>> _unsubscribe;
            private readonly bool _replayCurrent;

            public EventObservable(
                Func<T> getter,
                Action<Action<T>> subscribe,
                Action<Action<T>> unsubscribe,
                bool replayCurrent
            )
            {
                _getter = getter;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                Action<T> handler = observer.OnNext;
                _subscribe(handler);
                if (_replayCurrent)
                    observer.OnNext(_getter());

                return Disposable.Create(() => _unsubscribe(handler));
            }
        }

        private sealed class DerivedEventObservable<TSource, TResult> : Observable<TResult>
        {
            private readonly Func<TResult> _getter;
            private readonly Func<TSource, TResult> _selector;
            private readonly Action<Action<TSource>> _subscribe;
            private readonly Action<Action<TSource>> _unsubscribe;
            private readonly bool _replayCurrent;

            public DerivedEventObservable(
                Func<TResult> getter,
                Func<TSource, TResult> selector,
                Action<Action<TSource>> subscribe,
                Action<Action<TSource>> unsubscribe,
                bool replayCurrent
            )
            {
                _getter = getter;
                _selector = selector;
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
                _replayCurrent = replayCurrent;
            }

            protected override IDisposable SubscribeCore(Observer<TResult> observer)
            {
                Action<TSource> handler = value => observer.OnNext(_selector(value));
                _subscribe(handler);
                if (_replayCurrent)
                    observer.OnNext(_getter());

                return Disposable.Create(() => _unsubscribe(handler));
            }
        }
    }
}
