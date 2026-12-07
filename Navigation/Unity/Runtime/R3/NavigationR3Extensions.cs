using System;
using System.Collections.Generic;
using R3;

namespace UnityKits.Navigation
{
    public static class NavigationR3Extensions
    {
        public static Observable<bool> ObserveIsTransitioning(this ISceneNavigator navigator, bool replayCurrent = true)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<bool>(
                () => navigator.IsTransitioning,
                h => navigator.IsTransitioningChanged += h,
                h => navigator.IsTransitioningChanged -= h,
                replayCurrent
            );
        }

        public static Observable<float> ObserveTransitionProgress(
            this ISceneNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<float>(
                () => navigator.TransitionProgress,
                h => navigator.TransitionProgressChanged += h,
                h => navigator.TransitionProgressChanged -= h,
                replayCurrent
            );
        }

        public static Observable<IReadOnlyList<SceneSource>> ObserveStack(
            this ISceneNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<IReadOnlyList<SceneSource>>(
                () => navigator.Stack,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<SceneSource?> ObserveCurrent(this ISceneNavigator navigator, bool replayCurrent = true)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new DerivedEventObservable<IReadOnlyList<SceneSource>, SceneSource?>(
                () => navigator.Current,
                stack => stack.Count > 0 ? stack[stack.Count - 1] : null,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<SceneTransitionEvent> ObserveTransitionCompleted(this ISceneNavigator navigator)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventOnlyObservable<SceneTransitionEvent>(
                h => navigator.TransitionCompleted += h,
                h => navigator.TransitionCompleted -= h
            );
        }

        public static Observable<bool> ObserveIsTransitioning(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<bool>(
                () => navigator.IsTransitioning,
                h => navigator.IsTransitioningChanged += h,
                h => navigator.IsTransitioningChanged -= h,
                replayCurrent
            );
        }

        public static Observable<IReadOnlyList<ScreenRoute>> ObserveStack(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventObservable<IReadOnlyList<ScreenRoute>>(
                () => navigator.Stack,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<ScreenRoute?> ObserveCurrent(
            this IScreenNavigator navigator,
            bool replayCurrent = true
        )
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new DerivedEventObservable<IReadOnlyList<ScreenRoute>, ScreenRoute?>(
                () => navigator.Current,
                stack => stack.Count > 0 ? stack[stack.Count - 1] : null,
                h => navigator.StackChanged += h,
                h => navigator.StackChanged -= h,
                replayCurrent
            );
        }

        public static Observable<ScreenTransitionEvent> ObserveTransitionCompleted(this IScreenNavigator navigator)
        {
            if (navigator is null)
                throw new ArgumentNullException(nameof(navigator));

            return new EventOnlyObservable<ScreenTransitionEvent>(
                h => navigator.TransitionCompleted += h,
                h => navigator.TransitionCompleted -= h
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
                if (_replayCurrent)
                {
                    observer.OnNext(_getter());
                }

                Action<T> handler = observer.OnNext;
                _subscribe(handler);
                return new Unsubscriber<T>(_unsubscribe, handler);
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
                if (_replayCurrent)
                {
                    observer.OnNext(_getter());
                }

                Action<TSource> handler = value => observer.OnNext(_selector(value));
                _subscribe(handler);
                return new Unsubscriber<TSource>(_unsubscribe, handler);
            }
        }

        private sealed class EventOnlyObservable<T> : Observable<T>
        {
            private readonly Action<Action<T>> _subscribe;
            private readonly Action<Action<T>> _unsubscribe;

            public EventOnlyObservable(Action<Action<T>> subscribe, Action<Action<T>> unsubscribe)
            {
                _subscribe = subscribe;
                _unsubscribe = unsubscribe;
            }

            protected override IDisposable SubscribeCore(Observer<T> observer)
            {
                Action<T> handler = observer.OnNext;
                _subscribe(handler);
                return new Unsubscriber<T>(_unsubscribe, handler);
            }
        }

        private sealed class Unsubscriber<T> : IDisposable
        {
            private Action<Action<T>>? _unsubscribe;
            private Action<T>? _handler;

            public Unsubscriber(Action<Action<T>> unsubscribe, Action<T> handler)
            {
                _unsubscribe = unsubscribe;
                _handler = handler;
            }

            public void Dispose()
            {
                var unsubscribe = System.Threading.Interlocked.Exchange(ref _unsubscribe, null);
                var handler = System.Threading.Interlocked.Exchange(ref _handler, null);
                if (unsubscribe is not null && handler is not null)
                {
                    unsubscribe(handler);
                }
            }
        }
    }
}
